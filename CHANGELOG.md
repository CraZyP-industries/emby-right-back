# Changelog

## Unreleased

### Added
- **Automatic channel matching.** Catalog, provider ids, studio names, and air dates are read together. Studio-list order is ignored. A title with no clear home stays off branded channels and is listed as needing a channel. An owner choice wins and survives rescans. Matching stays on the server. Rules: [docs/CHANNEL-MATCHING.md](docs/CHANNEL-MATCHING.md).
- **Old-branding and streaming sub-channels.** New York can add 5.1 WNEW-TV, 9.1 My9, 9.2 UPN 9, 9.3 WOR-TV, 11.1 WB11, and 11.2 WPIX, plus 2.1 Paramount+, 4.1 Peacock, 7.1 Disney+, and 7.2 Hulu, along with Netflix, Apple TV+, Prime Video, and HBO Max. Extra channels sort as 9, 9.1, 9.2, 9.10, 10. Each sub-channel has its own drawn badge and stays in the lineup with a stand-by screen until it has at least 8 items and 12 hours. A saved shipped lettered number such as 9A is rewritten to 9.1 once. A number the owner typed is left alone. A default channel 9 name can be offered as Fox 5+. Fox 5+ is not treated as channel 5 or the FOX network. Numbers 180–199 stay reserved for streaming services. Rules: [docs/OLD-BRANDING-CHANNELS.md](docs/OLD-BRANDING-CHANNELS.md).

### Fixed
- **HLS segments, role, and release accept a channel number.** After a playlist is opened as `/RightBack/LiveTv/hls/101/live.m3u8` or `/RightBack/LiveTv/hls/9.1/live.m3u8`, players request relative segments under that same number. Those requests now resolve to the channel slug, the same way the playlist does. An unknown id still returns 404.
- **Movies with no first-aired network can air on movie channels.** A missing network is normal for a theatrical movie. Those movies may air on movie channels and on independent channels that carry movies, including Fox 5+ when it is set to Mixed. They stay off network affiliates, PBS, kids, music, and streaming channels. A TV movie with a known network still follows that network. An owner choice still wins. A movie that now has a home is not listed as needing a channel. An unknown series still needs a channel.
- **Empty channels stay in the lineup and play a stand-by screen.** A channel with nothing that fits, or one still below its minimum, keeps its number. The guide lists continuous Off Air entries. The channel returns to real programming when enough fitting content arrives. Hide empty channels is a setting, off by default. The settings page lists each empty channel and why it is empty. Unfitting shows are not borrowed to fill them.
- **Stand-by cards were redrawn so each look is distinct.** Color bars and the present-day card are unchanged. The other looks use larger lettering centered in the layout. Redesigned cards use original bitmap lettering and do not need a font installed on the server. Channel names keep their real capitalization. Text is inset from panel edges. Previously cached cards are not reused.
- **Stand-by screens can follow the channel's age or a requested look.** Automatic is the default. Through 1969 uses a black-and-white test card, 1970–1979 a warm stand-by slide, 1980–1989 the color-bars OFF AIR card, 1990–1999 a character-generator card, 2000–2009 early digital graphics, and 2010 or later the navy technical-difficulties card. An old-branding range that spans periods uses its start year. A regular channel uses the station year stored when a year is applied. Other channels use the present-day card. The owner setting Off-air screen style can pin one look for every channel. A client may send `offAirLook` on a tune; an unknown or missing value is ignored. Supported keys are listed on Capabilities and the client lineup. Host apps and plain M3U clients use the setting or Automatic.
- **Channel 9 rename recognizes shipped numbered names.** `WWOR 9 (My9)` and the other numbered labels the plugin has shipped can be offered the Fox 5+ name. A name the owner typed is kept.
- **Extra channels use decimal numbers.** Offered channels, the client lineup, XMLTV, M3U `tvg-chno`, Emby, the guide, stand-by screens, and settings use the same number, such as 9.1. The M3U name is the channel name, so Emby shows 9.1 and My9. A saved shipped letter such as 9A is rewritten once. Channel ids, tvg-ids, stream URLs, match overrides, station years, logo keys, and favorites stay the same. If 9.1 is already used, the lettered channel stays and the conflict is shown in settings.
- **Technical media text is not used as a guide title.** A name such as codec, bitrate, scan, and frame-rate text falls back to the series name, original title, episode title, or file name.
- **Client lineup cache single-flight.** A cold request that arrived just after the first build finished could start a second build. Concurrent cold requests now share one build.
- **Channel match and station-era saves clear the full client lineup cache.** Saving a channel match or applying a station year previously cleared only the bound client cache. The unbound lineup cache could keep serving the old channels. Both saves now clear the bound and unbound caches and rebuild the default lineup.
- **Channel schedules now follow network, PBS, cable, and streaming-original fit.** Local wizard channels previously played the unfiltered library, and cable presets fell back to every title when a genre list missed, so PBS could air *Hercules* and Disney Channel could air *Star Trek: Lower Decks*. Primetime stays on its original network in every market, including shows that ran on more than one network. First-run syndication may air on commercial channels. Cable, premium, and streaming originals stay off local broadcast channels and can still run on a cable channel they fit. PBS is public-television only. Year distinguishes reused titles such as *Teen Wolf* and *The Addams Family*. UPN and WB originals follow The CW, and in New York they air on 9.2 UPN 9 and 11.1 WB11. PBS breaks use station IDs, promos, or underwriting instead of regular commercials. A branded channel with zero fitting items stays in the lineup and plays a stand-by screen until a fitting title is added; the saved channel keeps its id and number. Thin branded channels repeat fitting titles and are reported on `GET /RightBack/LiveTv/Channels`. Rules: [docs/CHANNEL-PROGRAMMING-FIT.md](docs/CHANNEL-PROGRAMMING-FIT.md).
- **Stalled raw live streams close the TCP connection.** When the 90 second stall sweep closes a raw MPEG-TS reader, Emby and Jellyfin abort that connection so the socket does not stay open with a full send queue after ffmpeg has exited and the slot has been released. The abort runs only for that stall close. A normal end of stream, a client disconnect, a slow or paused reader inside the window, a slow source, and non-raw responses are unchanged. If an Emby server exposes no abort route, the previous cancel-and-dispose close is kept and one log line is written.
- **Daypart blocks keep the channel ExcludeKeywords list.** A daypart with its own genre, tag, or studio filter no longer lets excluded items back in. Year limits on the channel stay in force too. If the block then matches nothing, the channel's normal pool is still used.
- **Stuck raw live streams no longer pin every `LiveTvMaxConcurrentStreams` slot.** A raw MPEG-TS reader is closed only while a write or flush to that reader has been pending for 90 seconds, or when the response body never starts being written. The ffmpeg child is killed and the slot is released once. Waiting on ffmpeg or the source is not a reader stall, including a slow cold start. When the cap is full, those stalled raw streams are reclaimed before a new viewer is refused. Active, slow, and recently paused readers keep their slots. A reader that is still draining is left alone, because that looks the same as a viewer. RightBack TV standby HLS protection is unchanged. On-demand broadcast pause is unchanged.
- **Weather and TV Guide slides render on hosts without system fonts.** Minimal Emby/Jellyfin Docker images (for example TrueNAS) have no fontconfig fonts, so FFmpeg `drawtext` failed with "Cannot find a valid font for the family Sans" and produced 0-byte streams. The plugin now embeds Liberation Sans Regular (SIL Open Font License 1.1, license text embedded alongside), extracts it once to `<plugin data folder>/rightback-fonts` (or the temp directory), and passes it as `drawtext=fontfile=...` for every Weather and TV Guide text overlay on both hosts. If the font cannot be extracted, the previous behavior is kept.

### Changed
- Themed holiday presets `xmas-alt` and `henson-xmas` use `minimumItemCount` `4` while the global recommended minimum stays `8` and the `240`-minute runtime floor stays in place. `xmas-tv` is `Mixed` so it can include broadcast-era holiday TV episodes and specials with seasonal ad-pool pairing, distinct from movie-only `xmas-movies`. `henson-xmas` title matching includes `the christmas toy`.

### Added
- **`wbrb-original-filler` tag.** Tag an episode, movie, season, or series that already has its original commercials. Live TV and on-demand play the file as one piece with no plugin filler. The guide uses the file length. Scans and Repair skip the item and do not change chapters. See [Getting started](docs/GETTING-STARTED.md).
- **Proxy channel language filter.** FAST/IPTV proxy channels can be limited with an English-only toggle, a custom allowed-language list, and per-channel enable/disable overrides. Language is detected from a user override, then playlist tags, then XMLTV/EPG, then script/text, then conservative name hints, otherwise Unknown. Untagged channels can be auto-detected and persisted; generated proxy M3U emits `tvg-language` and XMLTV emits DTD-valid `display-name lang` plus programme `<language>`. Unknown-language channels stay enabled by default. The setup wizard can auto-tag channels missing language metadata. Defaults leave existing lineups unchanged. Commercial skip = None.
- **MIT-clean historical call-sign station DB.** `RightBack.Core` loads an embedded public-record catalog for the 12 built-in markets, including authored New York history (WABD → WNEW-TV → WNYW, WOR-TV → WWOR, WPIX affiliation spans). `GET /RightBack/Lineup` accepts optional `Year`. Omitting `Year` keeps present-day call signs. `POST /RightBack/Lineup/ApplyYear` (admin, dry run by default) renames decade or era local channels only when an admin applies a year.
- **Bundled public-domain ZIP-to-market map.** Generated from the US Census 2020 ZCTA-to-county file and a project-authored county map. `ZipDmaTablePath` remains an admin override. Sources, the generator (`tools/generate-zip-market-map.py`), and licensing are in `docs/DATA-LICENSE.md`.
- Client policy docs for Argosy / AYN Thor Max and Nostalgex: [docs/ARGOSY-AND-NOSTALGEX.md](docs/ARGOSY-AND-NOSTALGEX.md). Argosy on Thor Max is a best-effort handheld path behind Jellyfin Android TV and the stock Jellyfin app. Handheld Live TV starts with default HLS; `?profile=low-power` is documented when the default stream is too heavy. Nostalgex integration stays API-based in this repository, with stable JSON examples under `docs/examples/`.
- Locked **no commercial skip** rule in the user-facing docs: keep Jellyfin **Commercial skip = None**. Commercial breaks are never skippable.
- **Opt-in on-demand live-style broadcast playback.** `EnableOnDemandBroadcast` (default `false`) plays one movie or episode as a finite live stream with era-matched filler at `WBRB Break` marks. Unscanned episodes get mid-roll fallback. Closing bumper is off by default. MPEG-TS, native HLS, and a one-item M3U are available to any logged-in user or API key. Sessions count toward `LiveTvMaxConcurrentStreams`. Pause is allowed. Commercial skip stays None.

## 1.16.3 (2027-01-01)

### Fixed
- **Live HLS keeps recently unlisted segments longer** ([PR #154](https://github.com/CraZyP-industries/emby-right-back/pull/154)). The live HLS muxer now passes `-hls_delete_threshold 16`, so segments stay on disk for a while after they leave the 8-entry playlist. A player running a few seconds behind the live edge is less likely to request a segment that was already deleted and get a 404. On ffmpeg 7.1 the on-disk window grows from about 9 segments (about 18 seconds) to about 17 segments (about 34 seconds). Timeshift sessions that keep segments are unchanged. The idle sweep and a role-change handoff now log at INFO when they stop an HLS session, and a segment request that returns 404 logs the channel, the requested segment, and the first and last segment on disk. Commercial skip stays None. Includes v1.16.2.

### Notes
- Commercial skip stays None.

## 1.16.2 (2026-12-31)

### Fixed
- **Emby client lineup advertises remuxed proxy channels as direct HLS** ([PR #152](https://github.com/CraZyP-industries/emby-right-back/pull/152)). With MPEG-TS HLS remux on, `/RightBack/Client/Lineup` now sets `HlsPath` and `HlsUrl` to `/RightBack/LiveTv/Proxy/hls/{source}/{number}/live.m3u8` for remuxed channels, matching the rewritten `StreamUrl` and staying token-free. Native clients can open that playlist instead of falling back to Emby PlaybackInfo. `AdvertiseRemuxDirectHls` (default on) can hide those fields without turning remux off. Combined M3U output is unchanged. Jellyfin client lineup is unchanged. Off by default. Commercial skip stays None.

### Notes
- Commercial skip stays None.

## 1.16.1 (2026-12-31)

### Fixed
- **MPEG-TS HLS remux URLs carry the caller's API key** ([PR #149](https://github.com/CraZyP-industries/emby-right-back/pull/149)). With `EnableMpegTsHlsRemux` on, the proxy M3U and combined M3U rewrite MPEG-TS channels to `/RightBack/LiveTv/Proxy/hls/{sourceId}/{channelNumber}/live.m3u8`. Those URLs now use the same public base URL (including Emby's `/emby` prefix) and, when the playlist request included `api_key`, the same caller key as the proxy M3U and XMLTV guide. The remux playlist copies that key onto every segment URL. A request without auth is still rejected. Remux cold start still waits for 6 readable segments with the 20-second safety timeout. When the upstream stream returns 403, times out, or otherwise fails, the remux answers with a clear error instead of repeating HTTP 503 "still starting". Off by default. Keys are not written to logs. Commercial skip stays None.

### Notes
- Commercial skip stays None.

## Jellyfin host 2.3.2 (2027-01-01)

### Fixed
- **Live HLS keeps recently unlisted segments longer** ([PR #154](https://github.com/CraZyP-industries/emby-right-back/pull/154)). The live HLS muxer now passes `-hls_delete_threshold 16`, so segments stay on disk for a while after they leave the 8-entry playlist. A player running a few seconds behind the live edge is less likely to request a segment that was already deleted and get a 404. On ffmpeg 7.1 the on-disk window grows from about 9 segments (about 18 seconds) to about 17 segments (about 34 seconds). Timeshift sessions that keep segments are unchanged. The idle sweep and a role-change handoff now log at INFO when they stop an HLS session, and a segment request that returns 404 logs the channel, the requested segment, and the first and last segment on disk. Commercial skip stays None.

### Notes
- Commercial skip stays None.

## Jellyfin host 2.3.1 (2026-12-31)

### Fixed
- **MPEG-TS HLS remux URLs carry the caller's API key** ([PR #149](https://github.com/CraZyP-industries/emby-right-back/pull/149)). With `EnableMpegTsHlsRemux` on, the proxy M3U and combined M3U rewrite MPEG-TS channels to `/RightBack/LiveTv/Proxy/hls/{sourceId}/{channelNumber}/live.m3u8`. Those URLs now use the same public base URL and, when the playlist request included `api_key` or `ApiKey`, the same caller key as the proxy M3U and XMLTV guide. The remux playlist copies that key onto every segment URL. A request without auth is still rejected. Remux cold start still waits for 6 readable segments with the 20-second safety timeout. When the upstream stream returns 403, times out, or otherwise fails, the remux answers with a clear error instead of repeating HTTP 503 "still starting". Off by default. Keys are not written to logs. Commercial skip stays None.

### Notes
- Commercial skip stays None.

## 1.16.0 (2026-12-31)

### Added
- **Break sharing between Emby and Jellyfin** ([PR #146](https://github.com/CraZyP-industries/emby-right-back/pull/146)). `EnableBreakMarkSharing` (default `false`) lets one server export saved `WBRB Break` marks and the other import them. Sidecars are keyed by the path relative to `BreakMarkLibraryRoot`, plus file size, content hash, duration, and provider ids. A changed file is rejected. `BreakMarkShareDirectory` and `BreakMarkLibraryRoot` stay blank until set, and blank keeps sharing inactive. `GET /RightBack/BreakShare/Preview` never writes. Export and import default to dry run. Import still follows `DryRunPreviewOnly` and the scan lock, writes chapters only, and never writes media files. Setup: [docs/BREAK-MARK-SHARING.md](docs/BREAK-MARK-SHARING.md). Commercial skip stays None.
- **Opt-in combined-source M3U/XMLTV merge** ([PR #143](https://github.com/CraZyP-industries/emby-right-back/pull/143)). `EnableCombinedSourceMerge` (default `false`) normalizes proxy channel groups, tags sports channels and programmes, keeps per-source number ranges, and rewrites colliding tvg-ids so XMLTV channel ids still match the M3U. Safer de-duplication stays behind `EnableCombinedChannelDeduplication` and can follow `CombinedSourcePreferenceOrder` (blank = source list order). Admin preview: `GET /RightBack/LiveTv/Combined/Preview`. Blank settings keep the current combined feed. Commercial skip stays None.
- **Opt-in MPEG-TS to HLS remux** ([PR #144](https://github.com/CraZyP-industries/emby-right-back/pull/144)). `EnableMpegTsHlsRemux` (default `false`) copies proxied MPEG-TS streams into HLS segments so HLS-only clients can play them. Already-HLS upstream URLs stay unchanged. The remux uses the native HLS session manager, the 6-segment cold start, idle cleanup, and `LiveTvMaxConcurrentStreams`. Stream copy is tried first; a source-size encode is used only when copy cannot start, and the picture is never upscaled. WBRB channels keep their existing native HLS path. Blank settings keep upstream URLs as they are. Commercial skip stays None.

### Fixed
- **Idle tuner cleanup** ([PR #145](https://github.com/CraZyP-industries/emby-right-back/pull/145)). A dead HLS packager is stopped on the next sweep instead of holding its stream slot until the 30-second idle timeout. When `LiveTvMaxConcurrentStreams` is full, the host still reclaims stalled raw readers and idle HLS sessions, then evicts the oldest idle on-demand session that no client is reading. An open on-demand MPEG-TS reader is left alone, including a paused viewer. Refusal logs now say that stalled-reader, idle HLS, and idle on-demand eviction already ran.

### Notes
- New v1.16 features are opt-in and off by default: `EnableCombinedSourceMerge`, `EnableCombinedChannelDeduplication`, `EnableMpegTsHlsRemux`, and `EnableBreakMarkSharing`. Blank `CombinedSourcePreferenceOrder`, `BreakMarkShareDirectory`, and `BreakMarkLibraryRoot` keep those features inactive until set.
- Commercial skip stays None.

## Jellyfin host 2.3.0 (2026-12-31)

### Added
- **Break sharing between Emby and Jellyfin** ([PR #146](https://github.com/CraZyP-industries/emby-right-back/pull/146)). `EnableBreakMarkSharing` (default `false`) lets one server export saved `WBRB Break` marks and the other import them. Sidecars are keyed by the path relative to `BreakMarkLibraryRoot`, plus file size, content hash, duration, and provider ids. A changed file is rejected. `BreakMarkShareDirectory` and `BreakMarkLibraryRoot` stay blank until set, and blank keeps sharing inactive. `GET /RightBack/BreakShare/Preview` never writes. Export and import default to dry run. Import still follows `DryRunPreviewOnly` and the scan lock, writes chapters only, and never writes media files. Setup: [docs/BREAK-MARK-SHARING.md](docs/BREAK-MARK-SHARING.md). Commercial skip stays None.
- **Opt-in combined-source M3U/XMLTV merge** ([PR #143](https://github.com/CraZyP-industries/emby-right-back/pull/143)). `EnableCombinedSourceMerge` (default `false`) normalizes proxy channel groups, tags sports channels and programmes, keeps per-source number ranges, and rewrites colliding tvg-ids so XMLTV channel ids still match the M3U. Safer de-duplication stays behind `EnableCombinedChannelDeduplication` and can follow `CombinedSourcePreferenceOrder` (blank = source list order). Admin preview: `GET /RightBack/LiveTv/Combined/Preview`. Blank settings keep the current combined feed. Commercial skip stays None.
- **Opt-in MPEG-TS to HLS remux** ([PR #144](https://github.com/CraZyP-industries/emby-right-back/pull/144)). `EnableMpegTsHlsRemux` (default `false`) copies proxied MPEG-TS streams into HLS segments so HLS-only clients can play them. Already-HLS upstream URLs stay unchanged. The remux uses the native HLS session manager, the 6-segment cold start, idle cleanup, and `LiveTvMaxConcurrentStreams`. Stream copy is tried first; a source-size encode is used only when copy cannot start, and the picture is never upscaled. WBRB channels keep their existing native HLS path. Blank settings keep upstream URLs as they are. Commercial skip stays None.

### Fixed
- **Idle tuner cleanup** ([PR #145](https://github.com/CraZyP-industries/emby-right-back/pull/145)). A dead HLS packager is stopped on the next sweep instead of holding its stream slot until the 30-second idle timeout. When `LiveTvMaxConcurrentStreams` is full, the host still reclaims stalled raw readers and idle HLS sessions, then evicts the oldest idle on-demand session that no client is reading. An open on-demand MPEG-TS reader is left alone, including a paused viewer. Refusal logs now say that stalled-reader, idle HLS, and idle on-demand eviction already ran.

### Notes
- New v1.16 features are opt-in and off by default: `EnableCombinedSourceMerge`, `EnableCombinedChannelDeduplication`, `EnableMpegTsHlsRemux`, and `EnableBreakMarkSharing`. Blank `CombinedSourcePreferenceOrder`, `BreakMarkShareDirectory`, and `BreakMarkLibraryRoot` keep those features inactive until set.
- Commercial skip stays None.

## 1.15.10 (2026-12-31)

### Added
- **M3U proxy channel numbers stay inside each source's range** ([PR #139](https://github.com/CraZyP-industries/emby-right-back/pull/139)). Each source owns `[offset, offset + rangeSize - 1]`. `rangeSize` defaults to 10000 when omitted, so existing JSON keeps working. If another enabled source starts sooner, the range stops at that next offset minus 1. Unnumbered channels still start at offset+900 and wrap to the lowest free numbers in the range. A mapped number past the range end also falls back to a free number in the range. Reserved and virtual numbers stay skipped. A source with more channels than its range can hold leaves the extras out of the rewritten playlist, logs a warning with the dropped count, and reports that count on the proxy preview. Existing installs whose unnumbered channels already ran past a 1000-number block, such as 366 channels numbered 15900-16265 from offset 15000, keep those numbers because they sit inside the default 10000-number span. Catalog sources 1000 numbers apart, such as offsets 5000 and 6000, clamp so they cannot collide. WBRB virtual channels, holiday channels, and FieldStation42 export are unchanged.

### Fixed
- **Cold HLS start now lists enough media for AVPlayer** ([PR #140](https://github.com/CraZyP-industries/emby-right-back/pull/140)). A cold native HLS playlist used to return after about 2-5 seconds with 3 two-second segments. Apple TV and iOS AVPlayer will not start that close to the live edge, so playback sat with an empty buffer. The first playlist now waits until it lists 6 fully written segments (about 12 seconds of media), with a 20-second safety timeout. The HLS head start covers those 6 segments so the extra wait stays short. A warm join still answers on the first read. Off-air playlists, the 8-segment live window, and the HTTP 503 "still starting" path are unchanged.

### Notes
- Commercial skip stays None.

## Jellyfin host 2.2.10 (2026-12-31)

### Added
- **M3U proxy channel numbers stay inside each source's range** ([PR #139](https://github.com/CraZyP-industries/emby-right-back/pull/139)). Each source owns `[offset, offset + rangeSize - 1]`. `rangeSize` defaults to 10000 when omitted, so existing JSON keeps working. If another enabled source starts sooner, the range stops at that next offset minus 1. Unnumbered channels still start at offset+900 and wrap to the lowest free numbers in the range. A mapped number past the range end also falls back to a free number in the range. Reserved and virtual numbers stay skipped. A source with more channels than its range can hold leaves the extras out of the rewritten playlist, logs a warning with the dropped count, and reports that count on the proxy preview. Existing installs whose unnumbered channels already ran past a 1000-number block, such as 366 channels numbered 15900-16265 from offset 15000, keep those numbers because they sit inside the default 10000-number span. Catalog sources 1000 numbers apart, such as offsets 5000 and 6000, clamp so they cannot collide. WBRB virtual channels, holiday channels, and FieldStation42 export are unchanged.

### Fixed
- **Cold HLS start now lists enough media for AVPlayer** ([PR #140](https://github.com/CraZyP-industries/emby-right-back/pull/140)). A cold native HLS playlist used to return after about 2-5 seconds with 3 two-second segments. Apple TV and iOS AVPlayer will not start that close to the live edge, so playback sat with an empty buffer. The first playlist now waits until it lists 6 fully written segments (about 12 seconds of media), with a 20-second safety timeout. The HLS head start covers those 6 segments so the extra wait stays short. A warm join still answers on the first read. Off-air playlists, the 8-segment live window, and the HTTP 503 "still starting" path are unchanged.

### Notes
- Commercial skip stays None.

## 1.15.9 (2026-12-31)

### Fixed
- **HLS segments, role, and release accept a channel number** ([PR #136](https://github.com/CraZyP-industries/emby-right-back/pull/136)). After a playlist is opened as `/RightBack/LiveTv/hls/101/live.m3u8` or `/RightBack/LiveTv/hls/9.1/live.m3u8`, players request relative segments under that same number. Those requests now resolve to the channel slug, the same way the playlist does. An unknown id still returns 404.

### Notes
- Commercial skip stays None.

## Jellyfin host 2.2.9 (2026-12-31)

### Fixed
- **HLS segments, role, and release accept a channel number** ([PR #136](https://github.com/CraZyP-industries/emby-right-back/pull/136)). After a playlist is opened as `/RightBack/LiveTv/hls/101/live.m3u8` or `/RightBack/LiveTv/hls/9.1/live.m3u8`, players request relative segments under that same number. Those requests now resolve to the channel slug, the same way the playlist does. An unknown id still returns 404.

### Notes
- Commercial skip stays None.

## 1.15.8 (2026-12-31)

### Added
- **Automatic channel matching** ([PR #122](https://github.com/CraZyP-industries/emby-right-back/pull/122)). Catalog, provider ids, studio names, and air dates are read together. A title with no clear home stays off branded channels and is listed as needing a channel. An owner choice wins and survives rescans.
- **Old-branding and streaming sub-channels** ([PR #118](https://github.com/CraZyP-industries/emby-right-back/pull/118)). New York can add era and streaming channels. Extra channels use decimal numbers such as 9.1, and a saved shipped letter is rewritten once ([PR #126](https://github.com/CraZyP-industries/emby-right-back/pull/126)).

### Fixed
- **Channel schedules follow network, PBS, cable, and streaming-original fit** ([PR #116](https://github.com/CraZyP-industries/emby-right-back/pull/116)). Primetime stays on its original network. PBS is public-television only. A branded channel with nothing that fits stays in the lineup and plays a stand-by screen.
- **Station history for the first 12 TV markets** ([PR #125](https://github.com/CraZyP-industries/emby-right-back/pull/125)). NET and MHz Worldview stay public television.
- **Movies with no first-aired network can air on movie channels** ([PR #126](https://github.com/CraZyP-industries/emby-right-back/pull/126)). They stay off network affiliates, PBS, kids, music, and streaming channels.
- **Empty channels stay in the lineup and play a stand-by screen** ([PR #126](https://github.com/CraZyP-industries/emby-right-back/pull/126)). Hide empty channels is off by default. The guide lists continuous Off Air entries.
- **Fast channel changing reuses a cached client lineup** ([PR #120](https://github.com/CraZyP-industries/emby-right-back/pull/120)). Concurrent cold requests share one build. Saving a channel match or applying a station year clears both the bound and unbound lineup caches ([PR #133](https://github.com/CraZyP-industries/emby-right-back/pull/133)).

### Notes
- Commercial skip stays None.

## Jellyfin host 2.2.8 (2026-12-31)

### Added
- **Automatic channel matching** ([PR #122](https://github.com/CraZyP-industries/emby-right-back/pull/122)). Catalog, provider ids, studio names, and air dates are read together. A title with no clear home stays off branded channels and is listed as needing a channel. An owner choice wins and survives rescans.
- **Old-branding and streaming sub-channels** ([PR #118](https://github.com/CraZyP-industries/emby-right-back/pull/118)). New York can add era and streaming channels. Extra channels use decimal numbers such as 9.1, and a saved shipped letter is rewritten once ([PR #126](https://github.com/CraZyP-industries/emby-right-back/pull/126)).

### Fixed
- **Channel schedules follow network, PBS, cable, and streaming-original fit** ([PR #116](https://github.com/CraZyP-industries/emby-right-back/pull/116)). Primetime stays on its original network. PBS is public-television only. A branded channel with nothing that fits stays in the lineup and plays a stand-by screen.
- **Station history for the first 12 TV markets** ([PR #125](https://github.com/CraZyP-industries/emby-right-back/pull/125)). NET and MHz Worldview stay public television.
- **Movies with no first-aired network can air on movie channels** ([PR #126](https://github.com/CraZyP-industries/emby-right-back/pull/126)). They stay off network affiliates, PBS, kids, music, and streaming channels.
- **Empty channels stay in the lineup and play a stand-by screen** ([PR #126](https://github.com/CraZyP-industries/emby-right-back/pull/126)). Hide empty channels is off by default. The guide lists continuous Off Air entries.
- **Fast channel changing reuses a cached client lineup** ([PR #120](https://github.com/CraZyP-industries/emby-right-back/pull/120)). Concurrent cold requests share one build. Saving a channel match or applying a station year clears both the bound and unbound lineup caches ([PR #133](https://github.com/CraZyP-industries/emby-right-back/pull/133)).

### Notes
- Commercial skip stays None.

## 1.15.7 (2026-12-30)

### Added
- **`wbrb-original-filler` tag** ([PR #123](https://github.com/CraZyP-industries/emby-right-back/pull/123)). An item with this tag plays straight through with its own original commercials, and RightBack adds no breaks or filler.

### Fixed
- **Safety net for stalled raw live stream connections** ([PR #130](https://github.com/CraZyP-industries/emby-right-back/pull/130)). When the stall sweep closes a stalled raw live stream, the connection is aborted on Emby and Jellyfin. No test showed this was needed.

### Notes
- RightBack TV client fixes running on the maintainer's own server are not part of this release.
- Commercial skip stays None.

## Jellyfin host 2.2.7 (2026-12-30)

### Added
- **`wbrb-original-filler` tag** ([PR #123](https://github.com/CraZyP-industries/emby-right-back/pull/123)). An item with this tag plays straight through with its own original commercials, and RightBack adds no breaks or filler.

### Fixed
- **Safety net for stalled raw live stream connections** ([PR #130](https://github.com/CraZyP-industries/emby-right-back/pull/130)). When the stall sweep closes a stalled raw live stream, the connection is aborted on Emby and Jellyfin. No test showed this was needed.

### Notes
- RightBack TV client fixes running on the maintainer's own server are not part of this release.
- Commercial skip stays None.

## 1.15.6 (2026-12-30)

### Fixed
- **Stuck live streams** ([PR #117](https://github.com/CraZyP-industries/emby-right-back/pull/117)). A live stream whose viewer stops taking video for 90 seconds is closed and its slot freed. A slow source never counts as a stalled viewer, including a slow cold start. Active, slow, and recently paused viewers keep their slots.
- **Known limit:** a leftover connection that keeps pulling video is not fixed.

## Jellyfin host 2.2.6 (2026-12-30)

### Fixed
- **Stuck live streams** ([PR #117](https://github.com/CraZyP-industries/emby-right-back/pull/117)). A live stream whose viewer stops taking video for 90 seconds is closed and its slot freed. A slow source never counts as a stalled viewer, including a slow cold start. Active, slow, and recently paused viewers keep their slots.
- **Known limit:** a leftover connection that keeps pulling video is not fixed.

## 1.15.5 (2026-12-26)

### Security
- **Admin authorization on config-writing endpoints** ([PR #113](https://github.com/CraZyP-industries/emby-right-back/pull/113)). `SetupWizard/Apply` and `HolidayPresets/Apply` now enforce Administrator authorization on both Emby and Jellyfin so regular logged-in users cannot overwrite channels, ZIP codes, holiday presets, or plugin config.

### Fixed
- **FFmpeg `drawtext` double-quote escaping** ([PR #113](https://github.com/CraZyP-industries/emby-right-back/pull/113)). Movie/episode titles and weather alerts containing `"` are now escaped before building `drawtext` filter strings for Weather and TV Guide slides.
- **Break cache poisoning prevention** ([PR #113](https://github.com/CraZyP-industries/emby-right-back/pull/113)). `BreakChapterCache` no longer advances its cached version if a chapter reload throws.
- **M3U channel names with commas** ([PR #113](https://github.com/CraZyP-industries/emby-right-back/pull/113)). `ChannelLanguageTags` splits `#EXTINF` lines on the first unquoted comma instead of the last, preserving channel names like `NBC 4, New York`.
- **Bounded gzip XMLTV decompression** ([PR #113](https://github.com/CraZyP-industries/emby-right-back/pull/113)). `XmltvMerger.DecompressIfGzipped` now enforces the proxy response size cap when reading `.xml.gz` feeds.
- **On-Demand & Live HLS session lifecycle fixes** ([PR #113](https://github.com/CraZyP-industries/emby-right-back/pull/113)). Fixed the stop/dispose race in `OnDemandSessionManager.GetOrStartHls` (preventing leaked FFmpeg processes/temp folders), avoided spinning up a manager/timer during `OnDemandMpegTsStream.Dispose`, moved blocking session disposal outside locks in `LiveTvHlsSessionManager`, and fixed swapped `ArgumentException` arguments in `LiveTvOverlayRenderer.WritePng`.

## Jellyfin host 2.2.5 (2026-12-26)

### Security
- **Admin authorization on `SetupWizard/Apply` and `HolidayPresets/Apply`** ([PR #113](https://github.com/CraZyP-industries/emby-right-back/pull/113)). Both config-writing endpoints now require Administrator authorization.

### Fixed
- **Local C# code audit fixes** ([PR #113](https://github.com/CraZyP-industries/emby-right-back/pull/113)). Escapes double quotes in FFmpeg `drawtext` filters, prevents `BreakChapterCache` poisoning on reload error, fixes M3U `#EXTINF` comma splitting in `ChannelLanguageTags`, enforces the size cap in `XmltvMerger.DecompressIfGzipped`, fixes the `OnDemandSessionManager.GetOrStartHls` stop/dispose race and `OnDemandMpegTsStream.Dispose` shutdown allocation, moves blocking `LiveTvHlsSessionManager` disposal outside locks, and fixes `LiveTvOverlayRenderer.WritePng` `ArgumentException` argument order. Commercial skip = None.

## 1.15.4 (2026-12-26)

### Fixed
- **Weather and TV Guide slides render on hosts without system fonts** ([PR #107](https://github.com/CraZyP-industries/emby-right-back/pull/107)). Minimal Emby/Jellyfin Docker images (for example TrueNAS) have no fontconfig fonts, so FFmpeg `drawtext` failed with "Cannot find a valid font for the family Sans" and produced 0-byte streams. The plugin now embeds Liberation Sans Regular (SIL Open Font License 1.1, license text embedded alongside), extracts it once to `<plugin data folder>/rightback-fonts/LiberationSans-Regular.ttf` (or the temp directory), and passes it as `drawtext=fontfile=...` for every Weather and TV Guide text overlay on both hosts. If the font cannot be extracted, the previous behavior is kept.

### Docs
- **SD and HD CRT hardware setup guides** ([PR #106](https://github.com/CraZyP-industries/emby-right-back/pull/106)). `docs/SD-CRT-SETUP.md` adds the multi-channel coax (no HDMI) path, a `?profile=low-power` vs `?profile=crt` table, and FieldStation42 dry-run notes. `docs/HD-CRT-SETUP.md` covers component (`YPbPr`) and DVI/HDMI, clarifies `1080i`/`720p`/`480p`, documents `HdCrtAvoidUpscalingSd` (off by default), and updates troubleshooting.

## Jellyfin host 2.2.4 (2026-12-26)

### Fixed
- **Weather and TV Guide slides render on hosts without system fonts** ([PR #107](https://github.com/CraZyP-industries/emby-right-back/pull/107)). Minimal Emby/Jellyfin Docker images (for example TrueNAS) have no fontconfig fonts, so FFmpeg `drawtext` failed with "Cannot find a valid font for the family Sans" and produced 0-byte streams. The plugin now embeds Liberation Sans Regular (SIL Open Font License 1.1, license text embedded alongside), extracts it once to `<plugin data folder>/rightback-fonts/LiberationSans-Regular.ttf` (or the temp directory), and passes it as `drawtext=fontfile=...` for every Weather and TV Guide text overlay on both hosts. If the font cannot be extracted, the previous behavior is kept.

### Docs
- **SD and HD CRT hardware setup guides** ([PR #106](https://github.com/CraZyP-industries/emby-right-back/pull/106)). `docs/SD-CRT-SETUP.md` adds the multi-channel coax (no HDMI) path, a `?profile=low-power` vs `?profile=crt` table, and FieldStation42 dry-run notes. `docs/HD-CRT-SETUP.md` covers component (`YPbPr`) and DVI/HDMI, clarifies `1080i`/`720p`/`480p`, documents `HdCrtAvoidUpscalingSd` (off by default), and updates troubleshooting.

## 1.15.3

### Fixed
- **Cached now-playing lookups no longer wait on a full guide build** ([PR #103](https://github.com/CraZyP-industries/emby-right-back/pull/103)). When `NowCache` already has a usable window, `NowSchedules` and `TryNowSchedules` return it immediately instead of joining an in-flight `GuideCache` build, so live channel lookups no longer stall until the full guide finishes.
- **Cooling local bumpers no longer hide fresh affiliate bumpers** ([PR #103](https://github.com/CraZyP-industries/emby-right-back/pull/103)). `BumperSelector` filters excluded and cooling clips before applying station preference, so a cooling local clip falls back to a fresh affiliate clip instead of dropping to a generic bumper.
- **`LiveTvDefaultBreakSeconds` is honored in Live TV scheduling** ([PR #103](https://github.com/CraZyP-industries/emby-right-back/pull/103)). The setting applies to default channels and to channels that omit `breakTargetSeconds` or set it to `0`, while explicit per-channel overrides such as Movie Night's 150 seconds stay unchanged.
- **Consecutive stream failures reset after a healthy segment** ([PR #103](https://github.com/CraZyP-industries/emby-right-back/pull/103)). The live streamer resets its consecutive failure counter once a segment produces healthy output, so scattered hiccups over a long stream no longer add up to ending it.
- **The second filler probe keeps the MP4 faststart check** ([PR #103](https://github.com/CraZyP-industries/emby-right-back/pull/103)). `EmbyFillerConverter` runs the faststart check on its second `ffprobe` pass, so a non-faststart MP4 is no longer marked `UniversalOk`.
- **Live TV streams replenish their lookahead queue past 6 hours** ([PR #103](https://github.com/CraZyP-industries/emby-right-back/pull/103)). Live MPEG-TS and HLS streams extend their segment queue dynamically instead of ending when the initial lookahead runs out, and the refill advances past schedule gaps without replaying earlier content. Finite on-demand broadcasts stay finite.
- **Client disconnects unwrap `TargetInvocationException`** ([PR #103](https://github.com/CraZyP-industries/emby-right-back/pull/103)). Emby `StreamingHttpResult` unwraps reflection failures on `WriteAsync` and `FlushAsync`, so `IOException` and cancellation from a disconnected client reach the cleanup handlers.

## Jellyfin host 2.2.3

### Fixed
- **Cached now-playing lookups no longer wait on a full guide build** ([PR #103](https://github.com/CraZyP-industries/emby-right-back/pull/103)). When `NowCache` already has a usable window, `NowSchedules` and `TryNowSchedules` return it immediately instead of joining an in-flight `GuideCache` build, so live channel lookups no longer stall until the full guide finishes.
- **Cooling local bumpers no longer hide fresh affiliate bumpers** ([PR #103](https://github.com/CraZyP-industries/emby-right-back/pull/103)). `BumperSelector` filters excluded and cooling clips before applying station preference, so a cooling local clip falls back to a fresh affiliate clip instead of dropping to a generic bumper.
- **`LiveTvDefaultBreakSeconds` is honored in Live TV scheduling** ([PR #103](https://github.com/CraZyP-industries/emby-right-back/pull/103)). The setting applies to default channels and to channels that omit `breakTargetSeconds` or set it to `0`, while explicit per-channel overrides such as Movie Night's 150 seconds stay unchanged.
- **Consecutive stream failures reset after a healthy segment** ([PR #103](https://github.com/CraZyP-industries/emby-right-back/pull/103)). The live streamer resets its consecutive failure counter once a segment produces healthy output, so scattered hiccups over a long stream no longer add up to ending it.
- **Live TV streams replenish their lookahead queue past 6 hours** ([PR #103](https://github.com/CraZyP-industries/emby-right-back/pull/103)). Live MPEG-TS and HLS streams extend their segment queue dynamically instead of ending when the initial lookahead runs out, and the refill advances past schedule gaps without replaying earlier content. Finite on-demand broadcasts stay finite.

## 1.15.2

### Fixed
- **Faster cold guide builds after a restart** ([PR #98](https://github.com/CraZyP-industries/emby-right-back/pull/98)). After a restart the schedule timeline is empty, so each channel walked every UTC day from the schedule epoch while rebuilding, deduplicating, and re-sorting the commercial and bump pools on every break. Resolved commercial and bump pools are now cached per thread, with reusable scratch buffers and a count-only cooldown snapshot instead of a scan of every commercial. `NowSchedules` shares an in-flight `GuideCache` build, and concurrent cold Guide and live-plan walks for the same channel coalesce onto one epoch walk and reuse its window and checkpoints. Guide builds create the scheduler once and bound `Parallel.ForEach` to at most 8 workers. Schedule output stays deterministic and identical to the previous planner. The 28-channel guide performance test dropped from about 25 seconds to 10–11 seconds. Commercial skip = None.

## Jellyfin host 2.2.2

### Fixed
- **Faster cold guide builds after a restart** ([PR #98](https://github.com/CraZyP-industries/emby-right-back/pull/98)). Same Core thread-local commercial and bump pool caches, reusable scratch buffers, and count-only cooldown snapshot, plus `NowSchedules` sharing an in-flight `GuideCache` build, per-channel coalescing of concurrent cold Guide and live-plan epoch walks, and bounded guide parallelism, as Emby 1.15.2. Schedule output stays deterministic and identical to the previous planner. Commercial skip = None.

## 1.15.1

### Fixed
- **Cold XMLTV parsing and cache-only EPG lookup** ([PR #95](https://github.com/CraZyP-industries/emby-right-back/pull/95)). XMLTV language votes and programme text are parsed in one streaming `XmlReader` pass and cached by payload/URL. Combined `Client/Lineup`, `Client/TopShelf`, and `channels.m3u` use cache-only EPG lookup when the language filter is passthrough, so they no longer wait on a cold XMLTV download. Guide language filtering (`FilterGuideXmlForLanguage`) is a single pass and does not re-parse sources in `O(sources²)`. Commercial skip = None.
- **Strict ISO 639-1 language normalization** ([PR #95](https://github.com/CraZyP-industries/emby-right-back/pull/95)). Proxy language detection accepts only valid ISO 639-1 codes. Non-language tokens such as `cw` and network names such as `The CW` stay Unknown instead of being stamped as `tvg-language`. Commercial skip = None.
- **`henson-xmas` preview title keywords** ([PR #95](https://github.com/CraZyP-industries/emby-right-back/pull/95)). Preview keywords include `TitleKeywords`. Title-keyword matching ignores punctuation and matches movies and episodes, including `"The Christmas Toy"`. Commercial skip = None.

### Changed
- The 28-channel guide performance test retries once on a wall-clock budget miss. The 45-second budget is unchanged.

## Jellyfin host 2.2.1

### Fixed
- **Cold XMLTV parsing and cache-only EPG lookup** ([PR #95](https://github.com/CraZyP-industries/emby-right-back/pull/95)). Same Core streaming `XmlReader` XMLTV parser cached by payload/URL, cache-only EPG lookup on `Client/Lineup`, `Client/TopShelf`, and `channels.m3u` when passthrough, and single-pass `FilterGuideXmlForLanguage` without `O(sources²)` re-parsing as Emby 1.15.1. Commercial skip = None.
- **Strict ISO 639-1 language normalization** ([PR #95](https://github.com/CraZyP-industries/emby-right-back/pull/95)). Same Core ISO 639-1 language filter that rejects non-language codes such as `cw` / `The CW` as Emby 1.15.1. Commercial skip = None.
- **`henson-xmas` preview title keywords** ([PR #95](https://github.com/CraZyP-industries/emby-right-back/pull/95)). Same Core `TitleKeywords` and punctuation-insensitive title-keyword matching across movies and episodes, including `"The Christmas Toy"`, as Emby 1.15.1. Commercial skip = None.

### Changed
- The 28-channel guide performance test retries once on a wall-clock budget miss. The 45-second budget is unchanged.

## 1.15.0

### Added
- **Proxy channel language filtering** ([PR #90](https://github.com/CraZyP-industries/emby-right-back/pull/90)). FAST/IPTV proxy channels can be limited with an English-only toggle, a custom allowed-language list, and per-channel enable/disable overrides. Unknown-language channels stay enabled by default. Language is detected in layers: user override, then playlist tags, then XMLTV/EPG, then script and text, then conservative name hints, otherwise Unknown. Untagged channels can be auto-detected and persisted in `ProxyChannelLanguageTagsJson`. Generated proxy M3U emits `tvg-language` when known. XMLTV emits DTD-valid `display-name lang` plus programme `<language>`. New endpoints: `GET /RightBack/LiveTv/Proxy/Channels`, `POST /RightBack/LiveTv/Proxy/Channels/DetectLanguage`, and `POST /RightBack/LiveTv/Proxy/Channels/Language`. The Emby and Jellyfin setup wizards include a language step. Existing installs keep passthrough defaults. Commercial skip = None.

### Changed
- **Holiday preset floors and mixed holiday TV** ([PR #91](https://github.com/CraZyP-industries/emby-right-back/pull/91)). The global recommended holiday minimum stays 8 items and 240 minutes. `xmas-alt` and `henson-xmas` override the item floor to 4 while keeping the 240-minute runtime floor. `xmas-tv` is `Mixed` so it can include broadcast-era holiday TV episodes, specials, and seasonal ads, distinct from movie-only `xmas-movies`. `henson-xmas` title matching includes `the christmas toy`. Commercial skip = None.

## Jellyfin host 2.2.0

### Added
- **Proxy channel language filtering** ([PR #90](https://github.com/CraZyP-industries/emby-right-back/pull/90)). Same English-only toggle, custom allowlist, Unknown-enabled default, per-channel overrides, layered detection, persistent `ProxyChannelLanguageTagsJson` tagging, M3U `tvg-language`, DTD-valid XMLTV `display-name lang` and programme `<language>`, proxy channel language endpoints, and setup wizard language step as Emby 1.15.0. Commercial skip = None.

### Changed
- **Holiday preset floors and mixed holiday TV** ([PR #91](https://github.com/CraZyP-industries/emby-right-back/pull/91)). Same global 8-item / 240-minute holiday minimum, `xmas-alt` and `henson-xmas` 4-item override with the 240-minute floor intact, mixed `xmas-tv` matching, and `the christmas toy` title keyword as Emby 1.15.0. Commercial skip = None.

## 1.14.4

### Fixed
- **Faster schedule_ms and coalesced guide rebuilds** ([PR #87](https://github.com/CraZyP-industries/emby-right-back/pull/87)). Filler, bumper, promo, and commercial queries are cached inside the epoch walk. Multi-part grouping is cached across UTC days. Day-boundary checkpoints salt on `ContentStamp`, so an unchanged filler refresh keeps the checkpoint. Covering windows reuse a 5-minute grid. Cold HLS tunes reuse a single playback plan. Concurrent guide rebuilds share one in-flight build. Commercial skip = None.

## Jellyfin host 2.1.4

### Fixed
- **Faster schedule_ms and coalesced guide rebuilds** ([PR #87](https://github.com/CraZyP-industries/emby-right-back/pull/87)). Same Core cached filler, bumper, promo, and commercial queries, cached multi-part grouping across UTC days, `ContentStamp` checkpoint salt, 5-minute grid covering-window reuse, single-plan cold HLS tune reuse, and single-flight coalesced guide rebuilds as Emby 1.14.4. Commercial skip = None.

## 1.14.3

### Fixed
- **Live stream plan, guide.xml, and PlaybackSegmentKind** ([PR #84](https://github.com/CraZyP-industries/emby-right-back/pull/84)). Break-chapter reads are cached by item id, date modified, and runtime, with single-flight coalescing and no host I/O under the cache lock. Live stream, HLS, and CRT tunes reuse a cached guide or now-window instead of re-reading chapters for the whole channel. Unit timings on 28 channels and 560 items: movie-channel live plan 17 ms cold / 0 ms warm, TV-channel live plan 168 ms cold / 0 ms warm, 28-channel guide 492 ms cold / 0 ms warm. Guide and live-plan logs include `content_ms`, `chapters_ms`, `schedule_ms`, `filler_ms`, and `total_ms`. `Client/Lineup` and `Client/TopShelf` wait for the now-window so `PlaybackSegmentKind` populates whenever live state exists. `GetChannels` retains the 2-second cap. Commercial skip stays **None**.

## Jellyfin host 2.1.3

### Fixed
- **Live stream plan, guide.xml, and PlaybackSegmentKind** ([PR #84](https://github.com/CraZyP-industries/emby-right-back/pull/84)). Same Core chapter cache, cached guide or now-window reuse, guide and live-plan timing logs, and Lineup / TopShelf now-window wait as Emby 1.14.3. Commercial skip stays **None**.

## 1.14.2

### Fixed
- **Series library query NullReferenceException** ([PR #81](https://github.com/CraZyP-industries/emby-right-back/pull/81)). Snapshot hydration queried series with `MediaTypes = null`. Emby `InternalItemsQuery.RecursiveTaggedItems` reads `MediaTypes.Length` when `Recursive` is true and `IsFolder` is unset, and Jellyfin `TranslateQuery` does the same `MediaTypes.Length` check. Series queries now pass an empty `MediaTypes` array; movies and episodes stay video-only. Constructor-default `DtoOptions` are restored. Failed queries log the item type and still emit `query_ms` / `copy_ms` / `collections_ms` / `total_ms`. `HolidayPresets/Preview` logs library load failures and returns HTTP 500 with an error message instead of an empty match list. Commercial skip stays **None**.

## Jellyfin host 2.1.2

### Fixed
- **Series library query NullReferenceException** ([PR #81](https://github.com/CraZyP-industries/emby-right-back/pull/81)). Same Core series query, constructor-default `DtoOptions`, item-type failure logs, hydrate timing fields, and holiday preview HTTP 500 as Emby 1.14.2. Commercial skip stays **None**.

## 1.14.1

### Fixed
- **Library snapshot stampede** ([PR #78](https://github.com/CraZyP-industries/emby-right-back/pull/78)). Shared `LibrarySnapshotCache<T>` coalesces concurrent hydrates, uses a 20-minute TTL and a 30-minute stale-while-revalidate window, and stamps `LoadedUtc` when hydration completes. That replaces the 60-second expiry and start-timestamp stamp that caused overlapping Live TV requests to re-hydrate a large library several times. Hydration prefetches movies, episodes, and series in three queries, removes per-item `HasImage` and series database lookups, evaluates media gates without chapter reads, and logs `query_ms` / `copy_ms` / `collections_ms` / `total_ms` plus `hit` / `stale` / `coalesced`. `GetChannels` and `Client/Lineup` gate the lineup from the snapshot first and cap now/next wait at 2 seconds. Commercial skip stays **None**.

### Changed
- **Holiday preset numbering and matching** ([PR #78](https://github.com/CraZyP-industries/emby-right-back/pull/78)). Optional `startingChannelNumber` (default `401`; for example `124` yields `124–130` when those slots are free). Family presets `xmas-movies` and `xmas-tv` exclude cult, horror, and Henson titles. `xmas-alt`, `henson-xmas` (`muppet` / `henson` / `emmet otter` / `fraggle` / `sesame` / `john denver`), and `rankin-bass` matching is improved.

## Jellyfin host 2.1.1

### Fixed
- **Library snapshot stampede** ([PR #78](https://github.com/CraZyP-industries/emby-right-back/pull/78)). Same Core snapshot cache, hydration prefetch, media-gate evaluation, timing logs, and 2-second now/next cap as Emby 1.14.1. Commercial skip stays **None**.

### Changed
- **Holiday preset numbering and matching** ([PR #78](https://github.com/CraZyP-industries/emby-right-back/pull/78)). Same Core `startingChannelNumber`, family exclusions, and improved `xmas-alt` / `henson-xmas` / `rankin-bass` matching as Emby 1.14.1.

## 1.14.0

### Added
- **Optional themed holiday sub-channel presets and wizard setup** ([PR #74](https://github.com/CraZyP-industries/emby-right-back/pull/74)). Seven presets (`xmas-movies`, `xmas-alt`, `xmas-sitcoms`, `creepmas`, `henson-xmas`, `rankin-bass`, `xmas-tv`) start unselected (`defaultSelected=false`). The Halloween family / after-dark split stays staged and disabled. Matching uses `contentType` plus `minimumItemCount` / `minimumRuntimeMinutes`. `DuplicateCutPolicy` chooses which cut of a title to keep. `ChannelNumberAllocator` assigns conflict-free numbers. Dry-run preview reports proposed numbers, counts, runtime, selected and skipped cuts, and optional seasonal ad-pool pairing. Emby and Jellyfin wizard UI expose the flow. Short unclipped badge render tests cover the new logos. Commercial skip stays **None**.

### Fixed
- **Live TV timeout hotfix** ([PR #75](https://github.com/CraZyP-industries/emby-right-back/pull/75)). Live TV reuses one hydrated library snapshot and reads chapters only for items a channel keeps. Day-boundary schedule checkpoints preserve midnight-UTC carry-over. Stream, HLS, and CRT look up a single channel. Combined Lineup and Top Shelf reuse shared `NowSchedules`.

## Jellyfin host 2.1.0

### Added
- **Optional themed holiday sub-channel presets and wizard setup** ([PR #74](https://github.com/CraZyP-industries/emby-right-back/pull/74)). Same Core presets and wizard flow as Emby 1.14.0. All themed presets start unselected. Commercial skip stays **None**.

### Fixed
- **Live TV timeout hotfix** ([PR #75](https://github.com/CraZyP-industries/emby-right-back/pull/75)). Same Core snapshot, checkpoints, single-channel lookup, and shared `NowSchedules` as Emby 1.14.0.

## 1.13.3

### Added
- **Optional themed holiday sub-channel presets and a 6-step seamless setup flow** ([PR #68](https://github.com/CraZyP-industries/emby-right-back/pull/68)). `docs/ROADMAP-NEXT.md` records future-work presets (Holiday Movies & Specials, Alternative / Cult Holiday Classics, Classic Sitcom Holidays, Creepmas / Sci-Fi Holiday, Puppet & Stop-Motion Holiday Marathons, Original Broadcast / Time-Capsule Holiday, and Halloween Split), all disabled by default and gated by `minimumItemCount` / `minimumRuntimeMinutes`. The same note covers one-click wizard presets, library matching, collection / tag curation, conflict-free numbering and logo generation, dry-run preview with guide / playback sync, and optional seasonal ad-pool pairing.

### Changed
- **Movie commercial-break spacing** ([PR #71](https://github.com/CraZyP-industries/emby-right-back/pull/71)). Movies now keep a longer first act (`MovieFirstActSeconds` default `1080`, 18 minutes), then break about every 11 minutes (`MovieBreakIntervalSeconds` default `660`, was `900`). The last 30 minutes use tighter 9-minute spacing (`MovieLateActIntervalSeconds` default `540`, `MovieLateActWindowSeconds` default `1800`). Snaps still prefer nearby fades and scene cuts, and cannot pull the first break back into the opening act or into the credits tail. TV episode spacing is unchanged. Jellyfin Commercial skip stays **None**.
- **Restricted opt-in macOS self-hosted runner routing** ([PR #70](https://github.com/CraZyP-industries/emby-right-back/pull/70)). Trusted CI jobs can run on `imac-wbrb-restricted` when `USE_SELF_HOSTED_MACOS=true`. Ubuntu and Windows stay on GitHub-hosted runners. Fork and other untrusted pull requests stay on `macos-latest`. macOS jobs reuse an existing `ffmpeg` when present.

### Fixed
- **Holiday logo clipping** ([PR #69](https://github.com/CraZyP-industries/emby-right-back/pull/69)). Holiday `holiday-*` logo keys drop the `holiday-` prefix (`CHRISTMAS`, `HALLOWEEN`, …). `DrawFittedTitle` shrinks or wraps cable titles so glyphs stay inside the pill on the unchanged `320x180` canvas. The previous 12-character truncation is gone. After upgrading, clear the plugin `logos` disk cache so holiday badges redraw.
- **Midnight-UTC guide carry-over** ([PR #69](https://github.com/CraZyP-industries/emby-right-back/pull/69)). Virtual-channel guides and live playback share one continuous timeline across `00:00 UTC`. A program that starts before midnight finishes naturally, then the next day's order begins with no gap or overlap.
- **Stream-start / skip logging and schedule-mismatch guide refresh** ([PR #69](https://github.com/CraZyP-industries/emby-right-back/pull/69)). Stream start logs channel ID, program title, item ID, and start offset. Missing files log a skip warning. `EmbyGuideSync` / `JellyfinGuideSync` log a live-schedule mismatch and still queue a single, rate-limited Refresh Guide on startup or when the imported listings drift.

## Jellyfin host 2.0.3

### Added
- **Optional themed holiday sub-channel presets and a 6-step seamless setup flow** ([PR #68](https://github.com/CraZyP-industries/emby-right-back/pull/68)). Same roadmap note as Emby 1.13.3. Commercial skip stays **None**.

### Changed
- **Movie commercial-break spacing** ([PR #71](https://github.com/CraZyP-industries/emby-right-back/pull/71)). Same Core defaults as Emby 1.13.3: 18-minute first act, then 11-minute spacing, with 9-minute spacing in the last 30 minutes. TV episode spacing is unchanged. Commercial skip stays **None**.

### Fixed
- **Holiday logo clipping** ([PR #69](https://github.com/CraZyP-industries/emby-right-back/pull/69)). Same Core renderer as Emby 1.13.3. After upgrading, clear the plugin `logos` disk cache so holiday badges redraw.
- **Midnight-UTC guide carry-over** ([PR #69](https://github.com/CraZyP-industries/emby-right-back/pull/69)). Same Core timeline as Emby 1.13.3.
- **Stream-start / skip logging and schedule-mismatch guide refresh** ([PR #69](https://github.com/CraZyP-industries/emby-right-back/pull/69)). `JellyfinGuideSync` logs a live-schedule mismatch and still queues a single, rate-limited Refresh Guide on startup or when the imported listings drift.

## 1.13.2

### Added
- **Setup wizard holiday channel selection** ([PR #63](https://github.com/CraZyP-industries/emby-right-back/pull/63)). Christian and American holidays start checked; Jewish, cultural, and other groups start unchecked. The wizard shows matching item count and runtime against 8 items / 240 minutes and greys out thin holidays as `Needs more media`. Existing classic holiday override presets and names are unchanged.
- **Optional per-channel media-threshold auto-hide** ([PR #63](https://github.com/CraZyP-industries/emby-right-back/pull/63)). `minimumItemCount` and `minimumRuntimeMinutes` default to null. When set, a channel below either threshold is hidden from the M3U, XMLTV, Client/Lineup, schedules, and streams until a later library/guide rebuild finds enough matching media. Manual `enabled: false` still wins.

### Changed
- **Wizard holiday checkboxes stay unchecked below the media threshold** ([PR #64](https://github.com/CraZyP-industries/emby-right-back/pull/64)). Below-threshold holidays stay `defaultSelected` in the catalog, but the wizard leaves those boxes unchecked (`cb.checked = selected && meets`) and `collectSelectedHolidayIds` skips disabled checkboxes. Step 4 of 5 copy is clearer on both hosts.
- **Periscope Film title-card images replaced with hashes** ([PR #66](https://github.com/CraZyP-industries/emby-right-back/pull/66)). `periscope-open.pgm` and `periscope-end.pgm` are removed from the plugin. Detection uses 256-bit dHash/aHash fingerprints, so no third-party title-card image is bundled in the DLL. `EnableFillerCardCheck` stays off by default.
- **FAST / IPTV catalog sources clarified** ([PR #66](https://github.com/CraZyP-industries/emby-right-back/pull/66)). The 12 built-in catalog entries stay off by default (`EnabledCatalogSourceIds` is empty). They are optional third-party community playlists and can be ignored or replaced with custom `M3uProxySourcesJson` URLs.

## Jellyfin host 2.0.2

### Added
- **Setup wizard holiday channel selection** ([PR #63](https://github.com/CraZyP-industries/emby-right-back/pull/63)). Same Core catalog and wizard defaults as Emby 1.13.2. Christian and American holidays start checked; other groups start unchecked.
- **Optional per-channel media-threshold auto-hide** ([PR #63](https://github.com/CraZyP-industries/emby-right-back/pull/63)). `minimumItemCount` and `minimumRuntimeMinutes` default to null. Manual `enabled: false` still wins.

### Changed
- **Wizard holiday checkboxes stay unchecked below the media threshold** ([PR #64](https://github.com/CraZyP-industries/emby-right-back/pull/64)). Apply skips disabled holiday checkboxes. Commercial skip stays **None**.
- **Periscope Film title-card images replaced with hashes** ([PR #66](https://github.com/CraZyP-industries/emby-right-back/pull/66)). Same Core detector as Emby 1.13.2: 256-bit dHash/aHash fingerprints, with no third-party title-card image bundled.
- **FAST / IPTV catalog sources clarified** ([PR #66](https://github.com/CraZyP-industries/emby-right-back/pull/66)). The 12 built-in catalog entries stay off by default and are optional third-party community playlists.

## 1.13.1

### Added
- **Public-record historical call signs for the remaining 11 built-in markets** ([PR #60](https://github.com/CraZyP-industries/emby-right-back/pull/60)). `RightBack.Core` now carries FCC public-record call-sign and affiliation spans for every built-in market, not only New York. Present-day `GET /RightBack/Lineup` lookups without `Year` stay unchanged.

## Jellyfin host 2.0.1

### Added
- **Opt-in Jellyfin HLS timeshift / live rewind** ([PR #59](https://github.com/CraZyP-industries/emby-right-back/pull/59)). `EnableLiveTvTimeshift` defaults to **false**. Window and disk-cap settings match Emby. On-demand sessions still ignore timeshift.
- **Public-record historical call signs for the remaining 11 built-in markets** ([PR #60](https://github.com/CraZyP-industries/emby-right-back/pull/60)). Same Core catalog as Emby 1.13.1.

### Changed
- **Near-zero-length Commercial Media Segment markers.** `BreakSegmentPlanner` now emits a 1 ms (`EndTicks = StartTicks + 10,000`) `Commercial` marker at each `WBRB Break` point. A client that ignores skip guidance cannot skip show footage. Keep Jellyfin **Commercial skip = None**. Commercial breaks are never skippable.

## 1.13.0

### Added
- **Opt-in debug diagnostics and crash reports.** `EnableDiagnosticsReporting` (default `false`) keeps a local, bounded ring of recent plugin exceptions. Administrators can preview or download a redacted JSON bundle (`GET /RightBack/Diagnostics/Preview`, `GET /RightBack/Diagnostics/Download`) and open a pre-filled GitHub issue. `POST /RightBack/Diagnostics/Clear` empties the buffer. The endpoints return HTTP 403 while reporting is off. Nothing is sent automatically. Redaction scrubs secrets, local paths, IPs, emails, titles and IPTV/M3U URLs; ZIP / region is included only when `DiagnosticsIncludeZipRegion` is on.
- **Optional Xtream Codes API.** Off by default. IPTV apps such as TiviMate, UHF and Televizo can connect with a server URL, a dedicated username and a password. Settings store only a salted hash of that password. Endpoints: `player_api.php`, `get.php`, `xmltv.php`, and `/live/{username}/{password}/{stream_id}.ts` / `.m3u8`, at the server root and under `/RightBack/xtream`. While the API is off the calls return HTTP 403; a wrong login returns HTTP 401. See "IPTV apps: Xtream Codes API" in the README.
- **Opt-in broadcast overlays.** `EnableLiveTvBroadcastOverlays` (default false) can burn a Now/Next lower-third and a weather / alert ticker into Live TV streams. Both overlays are off until you enable them. The existing per-channel corner bug is unchanged.
- **GPU overlay compositing.** `EnableGpuOverlayCompositing` (default false) composites those overlays, and the corner bug when it is also on, with `overlay_vaapi`, `overlay_cuda`, `overlay_qsv` or `overlay_vulkan`. `LiveTvOverlayGpuBackend` defaults to `Auto`. A missing filter or device, an unread source size, or a GPU overlay that produces no output, falls back to the CPU `overlay` filter.
- Emby 4.10 ffmpeg 5.1 cannot hide a timed VAAPI or Vulkan overlay, so those backends split the segment at the banner end. A transparent channel bug stays on the CPU overlay when the VAAPI backend is selected, because `overlay_vaapi` blends with global alpha only.
- CRT scanlines and other display effects stay client-side in RightBack TV and are never baked into the stream.
- **Low-power Live TV stream profile.** `?profile=low-power` (aliases `lowpower`, `low_power`, `lp`) on the MPEG-TS stream (`/RightBack/LiveTv/stream/{channelId}`), the native HLS playlist (`/RightBack/LiveTv/hls/{channelId}/live.m3u8`), and the M3U tuner playlists (`/RightBack/LiveTv/channels.m3u?profile=low-power` and `/RightBack/LiveTv/Combined/channels.m3u?profile=low-power`). Aimed at Raspberry Pi Zero 2 W, older sticks, and lightweight analog broadcast players.
  - 720x480 4:3 canvas, 29.97 fps, SAR 8:9. 16:9 is letterboxed and narrower pictures are pillarboxed. Nothing is cropped.
  - Sources smaller than the 640x480 square-pixel box are never upscaled; they sit centered with black borders.
  - H.264 Constrained Baseline Level 3.1, no B-frames, one reference frame, CAVLC, `ultrafast` + `fastdecode`, about 1.5 Mbps (max 1.5 Mbps).
  - AAC stereo 48 kHz 128 kbps.
  - Each profile keeps its own HLS session. Playlist segment lines carry `profile=low-power`.
  - `GET /RightBack/LiveTv/Channels` adds `LowPowerStreamPath`, `LowPowerStreamUrl` and `LowPowerHlsPath`. `GET /RightBack/Client/Lineup` adds `LowPowerStreamPath` / `LowPowerStreamUrl` on WBRB virtual channels.
  - `GET /RightBack/Capabilities` lists `StreamProfiles`: `default`, `crt`, `hd-crt`, `low-power`.
  - The settings page documents the profile. FieldStation42 streaming export accepts `Profile=low-power`. TV Guide and Local Weather synthetic channels honour it too.
  - `?profile=crt`, `?profile=hd-crt` and the default stream are unchanged.
- **Channel groups and program genres for IPTV apps.** The XMLTV guides now write each program's Emby genres (and, for episodes, the series genres) as `<category>` tags next to the daypart, holiday and marathon ones. Virtual channels get a `group-title` such as `Locals`, `Kids`, `Comedy`, `Movies`, `Drama`, `Sci-Fi`, `Classic TV`, `Weather` or `Guide` in both M3U playlists, and the same value in `Client/Lineup` `Group`. Before, every channel was in `We'll Be Right Back`, which stays the fallback. A new optional `groupTitle` channel setting (also on the settings page and in Channel Packs) overrides the choice. See "Categories and genres in IPTV apps" in the README.
- **HLS or MPEG-TS in M3U playlists.** `/RightBack/LiveTv/channels.m3u` and `/RightBack/LiveTv/Combined/channels.m3u` accept `?format=hls` or `?format=ts` / `mpegts` (case-insensitive). The plugin setting `LiveTvM3uStreamFormat` is the default and stays `ts` so existing tuners keep MPEG-TS URLs. HLS points each WBRB channel at `/RightBack/LiveTv/hls/{channelId}/live.m3u8`. `profile` and, when `IncludeToken=true`, `api_key` are copied onto those URLs. Combined playlists leave upstream FAST/IPTV channels unchanged. The setting is on the Live TV section of the plugin page.
- CRT hardware setup guides: [docs/CRT-HARDWARE-GUIDES.md](docs/CRT-HARDWARE-GUIDES.md), [docs/SD-CRT-SETUP.md](docs/SD-CRT-SETUP.md), and [docs/HD-CRT-SETUP.md](docs/HD-CRT-SETUP.md), linked from the README.
- **Optional Live TV timeshift / live rewind.** `EnableLiveTvTimeshift` (default `false`) keeps a rolling window of native HLS `.ts` segments so a viewer can pause and rewind a virtual channel. `LiveTvTimeshiftWindowMinutes` defaults to 30 and is clamped to 5–120. `LiveTvTimeshiftMaxDiskMb` defaults to 512 and is clamped to 32–4096 per HLS session, dropping the oldest segments first so a runaway channel cannot fill the disk. The served playlist stays a live sliding window with no `#EXT-X-ENDLIST`; `#EXT-X-START` keeps new viewers near the live edge. Idle timeout, eviction and session teardown delete every retained segment. `/RightBack/Capabilities` reports `LiveTvTimeshift` and `LiveTvTimeshiftWindowMinutes`.

### Fixed
- **Plugin settings page stopped loading.** The page asked Emby for a URL with an empty name, and Emby 4.8, 4.9 and 4.10 throw "Url name cannot be empty". The page now builds the server address from a real plugin route, so the saved settings and the Live TV and Xtream addresses fill in.
- **Xtream login cache and HLS channel ids.** Changing the Xtream username now drops the previous login immediately. A correct login that arrives while another password check is running waits and is accepted. HLS accepts the same channel ids as the MPEG-TS streams, including Unicode letters and long ids. A long id is shortened only in the temporary HLS folder name.
- **Native HLS on Emby 4.9 and 4.10 Linux packages.** The HLS packager no longer starts ffmpeg with a working directory outside Emby's install folder. Those packages ship an ffmpeg whose loader path is relative to that folder, so the process failed with "No such file or directory".

## Jellyfin host 2.0.0

### Added
- **Jellyfin 12 host.** `RightBack.Jellyfin` targets Jellyfin 12.x on .NET 10 and references `RightBack.Core` directly. The plugin id is `7c2e9b14-6a58-4d3f-9e71-2b8c0f4a6d15`. The Emby plugin id is unchanged.
- **Media Segments.** Saved break chapters are published as Jellyfin `Commercial` segments. The provider reads chapters already stored by the break scanner.
- **Jellyfin HTTP endpoints** for M3U, XMLTV, MPEG-TS, HLS, capabilities, lineup, logos, filler breaks, and the Apple TV client lineup and Top Shelf payloads. Logos are anonymous. Other routes use Jellyfin authentication. Admin routes require elevation.
- **Settings page and scheduled tasks** for the overnight break scan, the overnight filler checks, and stream health.
- **Packaging.** `build.yaml` and `meta/jellyfin-manifest.json` (`targetAbi` `12.0.0.0`). Install notes are in `docs/JELLYFIN-V2.md`.

### Notes
- Jellyfin 12 accepts `?ApiKey=` and rejects legacy `?api_key=` once legacy authorization is off. The Jellyfin host rewrites playlist and guide URLs to `ApiKey`.
- The filler converter, Library Optimizer, and baked-in bars jobs are not included in the Jellyfin host.

## 1.12.0

### Added
- **Optional HDHomeRun tuner.** `EnableHdHomeRunEmulation` (off by default) lets Plex, Channels DVR and Jellyfin add the virtual channels as a network tuner. `discover.json`, `lineup_status.json`, `lineup.json` and `device.xml` are served at the server root and under `/RightBack/hdhr`, with no API key, and only to the local network. Stream addresses in the lineup never include a key. The settings page shows the address to enter in each app. See "HDHomeRun tuner" in the README.
- **Optional custom logo folder.** `CustomLogoDirectory` (blank by default) lets you drop your own `.png` (or `.webp` / `.jpg`) station logos into a folder mounted in Emby. `GET /RightBack/Logos/{slug}` checks that folder first — by exact slug, lowercase callsign, then channel number — and falls back to the built-in generated badge. Path traversal, null bytes and symlink escapes are rejected. The repository still ships no copyrighted network logos.
- **Automatic channel logos.** When a channel has no custom `logoUrl`, the plugin serves a built-in 320x180 PNG from `GET /RightBack/Logos/{key}` (`Content-Type: image/png`, cached in memory and on disk). Every built-in market affiliate gets a local badge with callsign, channel number and network colors; every cable preset, default virtual channel, TV Guide and Local Weather channel gets a distinct badge. Custom `logoUrl` values still win. Logos appear on `/RightBack/Client/Lineup`, `/RightBack/Client/TopShelf` (`ArtworkUrl` fallback), XMLTV `<icon>`, M3U `tvg-logo`, and `/RightBack/LiveTv/Channels` (`LogoUrl` / `ImageUrl` / `HasImage`). The logo GET is marked `[Unauthenticated]` so Apple TV and Emby image loaders can fetch it on the LAN. When Emby fetches `guide.xmltv` or `channels.m3u` with `?api_key=`, plugin-hosted logo URLs on that response keep the same key. Cached guides and Client JSON stay token-free.
- **Baked-in bars (optional scheduled task).** Finds videos with letterbox or pillarbox bars in the file, tags confirmed ones `BakedBars`, and can crop the tagged ones overnight at low priority. Tagging and cropping have separate switches, both off by default, and cropping starts in dry run. After a verified crop the original is removed, including when the container changes. A failed crop leaves the original untouched. Dry run never changes a file. See "Baked-in bars" in the README.

- **Overnight filler checks.** Three scheduled tasks for the Filler library, all off by default. They only read media files, run at low priority with a rest after every clip, pause while anyone is watching, and look at an unchanged file once.
  - `EnableFillerCardCheck` tags clips that begin or end with a still Periscope Film title card `PeriscopeFilmCard`. The clips stay in rotation.
  - `EnableFillerPromoTagging` tags promos for one show or movie `promo-for:<title>`, by file name and Emby metadata. Existing tags are kept.
  - `EnableFillerLoudnessScan` measures clips ahead of time for `FillerLevelingMode = cap`.
  - Shared settings: `FillerJobsHour` (1), `FillerJobsStopHour` (7), `FillerJobsMaxClipsPerNight` (300), `FillerJobsPauseSeconds` (2).
- **Softer joins between filler clips.** In Live TV streams each filler clip fades its audio and picture in and out over 0.2 seconds (6 frames at 30 fps), so a join dips briefly to black and silence instead of cutting. Next to a show only the filler side fades. Repeats of the off-air loop clip do not dip. Filler files are not changed.
- **Limit on loudness jumps.** New `FillerLevelingMode` (default `cap`) and `FillerMaxJumpDb` (default `6`, clamped `0..20`). Clips keep their own loudness, so a commercial can be louder than the show. Only a step larger than the limit, from the show or from the clip before, is reduced to it. Clips and the last minute of the show are measured in the background before they air. `FillerLevelingMode = match` keeps the earlier behavior of one loudness for every clip.

- **Filler pools by tag or collection.** A channel can pick its commercials, bumpers and idents by Emby tag or Collection (`fillerPools`, also on the settings page and in Channel Packs). An empty pool plays the normal filler, and the break audit reports it. Channels without pools are unchanged.

### Changed
- The Library Optimizer and the new task never replace files at the same time, and the optimizer skips a file that changed since its audit.
- `EnableFillerLoudnessNormalization` now turns either kind of leveling on or off. `FillerTargetLufs` sets the level in `match` mode; in `cap` mode it is only used when the show's loudness is not known.
- **Channel list and TV guide are cached.** `LiveTv/Channels`, `LiveTv/guide.xmltv` (also `guide.xml` and `guide`) and the combined guide reuse finished schedules for 5 minutes, then for up to 10 more while one background build replaces them. Before, every request built all schedules again, and `Channels` built each one twice. Saving settings drops the cache; library and break-mark changes replace it. Cached data holds no API key, and guides are kept apart by server address. New response header on the first two: `X-Wbrb-Cache`. See "Schedule cache" in the README.
- **Faster first guide.** One guide build reads the library and break marks once for all channels instead of once per channel, and filler selection does less repeated work. The schedules themselves are unchanged.
- **Emby's guide import no longer waits for a build** when the plugin starts it: the check that decides on the import leaves its guide in the cache.

### Fixed
- **Local affiliate logos classified as IND.** Names such as `WNBC 4 (NBC)` produced the slug `local-wnbc-4-4`, which missed the built-in station lookup and rendered an Independent badge. Every built-in US-market affiliate, and custom channels whose name or metadata includes `(NBC)`, `(CBS)`, `(ABC)`, `(FOX)`, `(PBS)`, `(CW)` and similar, now keep the correct network badge and accent color.
- **HTTPS logo URLs behind a reverse proxy.** XMLTV `<icon src>` and M3U `tvg-logo` now honor `X-Forwarded-Proto: https` (first comma-separated value) and a valid `X-Forwarded-Host`, so a public URL such as `https://emby.example` is not rewritten to `http://`.
- **Channel logo HTTP 401 on Emby 4.10.** Since Emby 4.8.0.37, plugin routes require a token unless the request DTO has `[Unauthenticated]`. `GET /RightBack/Logos/{key}` now carries that attribute, so Emby's Live TV image downloader can fetch XMLTV/M3U logos without a token. As a fallback, when the guide or playlist request itself included `?api_key=`, plugin-hosted `/RightBack/Logos/` URLs on that XMLTV/M3U response keep the key. The key is never written into the schedule cache, Client/Lineup cache, or third-party `logoUrl` values.
- **Corrupt-packet marks at joins.** MPEG-TS continuity counters no longer restart at every segment, which made readers mark the last picture before each join as corrupt.

## 1.11.0

### Added
- **Picture format and decade in `Client/Lineup`.** Channels gain `AspectRatio`, `AspectRatioValue`, `IsInterlaced` (the file on the air now) and `Decade`. `CurrentProgram` and `NextProgram` gain the first three for the show itself. All are optional and `null` when unknown. Caching and gzip are unchanged.
- **Emby's guide follows the live schedule.** When the listings Emby imported no longer match the live schedule, the plugin runs Emby's Refresh Guide task. It checks after settings, library and break-mark changes and once an hour. Setting: `LiveTvGuideAutoRefresh` (default true). It acts only when Emby uses this plugin's XMLTV address.
- **Library Optimizer (optional scheduled task).** Added `RightBackLibraryOptimizer` scheduled task (off by default, `EnableLibraryOptimizerTask = false`) with host-free decision logic in `RightBack.Core/Encoding` (`LibraryOptimizerAuditor`, `LibraryOptimizerEncoder`, `LibraryOptimizerFileSwapper`).
  - **Read-only audit:** Audits admin-selected libraries (`LibraryOptimizerLibraries`, always skipping the Filler library), records video/audio codecs, container, resolution, bitrate, and size, and flags legacy video codecs (`MPEG-2`, `VC-1`, `DivX`/`Xvid`/`mpeg4`) and bloated H.264 above resolution-based bitrate budgets with estimated space savings. Never modifies files.
  - **API report:** Exposed via `GET /RightBack/LibraryOptimizer/Report` (`[Authenticated]`, supports `?Refresh=true`, `?Limit=`, `?FlaggedOnly=true`) so the RightBack TV Apple TV client can read the audit report. File details and refresh are for administrators; other users get totals only.
  - **Optional conversion:** Separate switch (`LibraryOptimizerEnableConvert = false`), dry-run on by default (`LibraryOptimizerDryRun = true`), capped per night (`LibraryOptimizerMaxItemsPerNight = 5`), low priority, automatically pauses while any Emby playback session or plugin Live TV stream is active, including an encode that is already running, and also when Emby's sessions cannot be read. Outputs HEVC by default (`LibraryOptimizerVideoCodec = "hevc"`, optional `"h264"`), AAC or AC-3 audio (`LibraryOptimizerAudioCodec = "aac"`, stream-copying already compatible audio), preserves subtitles and chapters, forces 2-second keyframes, never upscales, verifies the temp file with `ffprobe` (duration, codecs, resolution, tracks, chapters, keyframe spacing) before replacing, and keeps the original as a timestamped backup for `LibraryOptimizerBackupRetentionDays` (default `7` days), named `.wbrb-opt-bak.<timestamp>.<ext>.bak` so Emby does not list it as an extra item. Expired backups are cleaned up on every run of the task, also with conversion off or in dry run. Files that failed 3 times are skipped until they change, or for 30 days, so they do not use up the nightly limit.
- **Idle live-stream eviction.** Added `IdleHlsEvictionPolicy` and thread-safe `StreamSlotLimiter` in `RightBack.Core/LiveTv`. When the shared `LiveTvMaxConcurrentStreams` cap (default `2`, unchanged) is full and a new HLS or raw MPEG-TS stream needs a slot, the least recently used idle HLS session (no playlist or segment request for at least 8 seconds) is closed and its slot is given to the new stream. Active HLS sessions and open raw MPEG-TS connections are never evicted; if every slot is actively watched, HTTP 503 ("Too many live streams.") is still returned.
- **Standby-aware eviction.** HLS clients can mark muted pre-warm players with `rbviewer=<id>` and `rbrole=standby` on `live.m3u8`, and promote or demote a running player with `POST /RightBack/LiveTv/hls/{ChannelId}/role`. When the cap is full, a session used only as standby is closed after idle ones and before refusing the new stream. A session with any watching viewer is never closed, and clients that send no marker behave as before. See "Standby players (HLS)" in the README.

### Changed
- **Break marks on items with disc chapters.** The overnight scan no longer skips items that have real chapters. It adds break marks and keeps those chapters. Uniform 5-minute chapters are still ignored. The `SkipItemsWithRealChapters` setting is removed.
- **Faster cold HLS start.** HLS sessions send their first 8 seconds of video at once (was 4), so the three-segment first playlist no longer waits for real time. In a 4-core software-encoding test the median went from about 2.3 to 0.5 seconds. The playlist lists 8 segments (was 6). The stream cap and eviction rules are unchanged.
- **The XMLTV guide covers 48 hours** (was 24).

### Fixed
- **Guide and live schedule disagreed after midnight UTC.** The guide let the last program of the day run over, while the live schedule starts over at 00:00 UTC.
- **Slow tunes while several streams run.** Every running ffmpeg held a shared worker thread, which could delay the next cold start by seconds.
- **Break-pacing audit** now uses each channel's own fallback break interval, not only the global one.
- **Repair** no longer rewrites an item every night when a break and a real chapter share the same time.
- **Combined guide ids.** Virtual channels in `Combined/guide.xmltv` now also use the ids of the combined M3U.

## 1.9.1

### Added
- **In-memory single-flight cache + gzip compression for `/RightBack/Client/Lineup` & `/RightBack/Client/TopShelf`.** Host-free `ClientResponseCache` stores pre-serialized UTF-8 JSON and pre-compressed gzip bytes per cache key with a 30-second fresh TTL, 5-minute stale-while-revalidate background refresh, and single-flight deduplication on cold misses. Returns `Vary: Accept-Encoding`, `Cache-Control: private, max-age=15`, `X-Wbrb-Cache: HIT|STALE|MISS`, and `Content-Encoding: gzip` when the client sends `Accept-Encoding: gzip` (>80% smaller payloads for RightBack TV Apple TV startup). Automatically invalidated on plugin config save, stream health updates, Channel Pack import, and Setup Wizard apply, with background warmup support (`WarmClientCaches`).
- **Era-authentic Weather Channel themes matched to the selected OSD theme.** Added `WeatherChannelThemeResolver` (`1980s WeatherStar 3000`, `1990s WeatherStar 4000`, `2000s WeatherStar XL / IntelliStar`, and `Modern HD Broadcast`), `OsdTheme` (`80s-crt`, `90s-cable`, `2000s-digital`, `modern-hd`, `monochrome`), and `WeatherThemeMode` (`auto` default follows `OsdTheme`, or manual era override). Wired into `WeatherSlideRenderer`, `GET /RightBack/Weather/Current` (`?OsdTheme=` / `?Theme=`), `ChannelPackExchange`, and the Emby settings UI.
- **Verification.** 1,246 xUnit tests passing (31 new in `V191CacheGzipWeatherThemesTests`), including single-flight concurrency, stale-while-revalidate, >70% gzip compression parity, OSD-to-Weather-Channel theme mapping, and real `ffmpeg` MPEG-TS renders for WeatherStar 3000, WeatherStar 4000, and IntelliStar.

## 1.9.0

### Added
- **First-Run Setup Wizard (Onboarding).** Host-free `SetupWizardPlanner` in `RightBack.Core`, Emby endpoints `GET /RightBack/SetupWizard/Status` and `POST /RightBack/SetupWizard/Apply`, and a guided 4-step Setup Wizard banner/panel at the top of the Emby settings page (ZIP & market lineup, Filler pool check, display profile `modern-hd` / `sd-crt` / `hd-crt` / `mixed`, safe channel merge).
- **Free NOAA/NWS Local Weather & "Local on the 8s" Channel.** Built-in US ZIP coordinate lookup and `LocalWeatherService` (`api.weather.gov`, no API key, 30-minute cache, offline/non-US graceful fallback), `GET /RightBack/Weather/Current`, and retro `WeatherSlideRenderer` supporting short weather bumpers and the optional `weather-local` virtual channel (default slot `36`, auto-shifted on conflict).
- **Rolling TV Guide / Prevue Channel.** Synthetic `tv-guide` virtual channel (default slot `99`, auto-shifted on conflict) wired into `Channels`, `channels.m3u`, `guide.xml`, MPEG-TS, and HLS, rendering live "Now & Next" listings across enabled WBRB channels for Default, `?profile=crt`, and `?profile=hd-crt`.
- **Multi-Audio, Subtitle Selection & Date-Range Content Filtering.** Added `PreferredAudioLanguage`, `PreferredSubtitleLanguage`, `BurnInSubtitles`, `MinYear`, and `MaxYear` to `VirtualChannelDefinition`, `ChannelContentFilter`, `ChannelPackExchange`, and `LiveTvFfmpegArgs` (using ffmpeg's safe optional `-map 0:a:m:language:<lang>:? -map 0:a:0?` fallback).
- **CEA-608 Closed-Caption Pass-Through (opt-in).** Added `EnableClosedCaptions608` (default `false`) and `ClosedCaptionArgs` to pass through ATSC A/53 closed-caption SEI data (`-a53cc 1` on `libx264`/NVENC) and preserve caption/subtitle tracks or sidecar `.srt`/`.scc` streams in MPEG-TS.
- **Verification.** 1,215 xUnit tests passing (12 new in `V190WizardWeatherCrtTests`), including real `ffmpeg` MPEG-TS render checks for the TV Guide grid, Weather card, multi-audio fallback, and `-a53cc 1`.

## 1.8.0

### Added
- **Filler loudness control.** Configurable EBU R128 loudness normalization (`EnableFillerLoudnessNormalization`, default `true`; `FillerTargetLufs`, default `-16.0`, clamped `-30.0..-10.0`) and relative commercial volume trim (`FillerVolumeDb`, default `-2.0` dB, clamped `-12.0..+6.0`) applied only to Live TV filler segments (commercials, bumpers, idents, sign-offs) without altering main show audio. Also adds `FillerConvertNormalizeAudio` (default `true`) so the overnight Filler converter applies `loudnorm` whenever it is already re-encoding audio (never forcing remux-only clips to re-encode).
- **Channel Pack export & import.** Portable versioned JSON Channel Packs (`schemaVersion: 1`) containing channels, dayparts, holiday presets, and break/loudness settings — never secrets, API keys, or server tokens. New endpoints `GET /RightBack/ChannelPack/Export` and `POST /RightBack/ChannelPack/Import` (supporting `mode=merge` default or `mode=replace`, `dryRun=true` preview, and channel-number collision protection), plus Export / Preview / Apply controls on the settings page.
- **FieldStation42 Station API (`:4242` / `X-API-Key`) & `streaming` station export.** Extends `GET /RightBack/LiveTv/FieldStation42/Export` with `?Mode=streaming&Profile=crt` to export FS42 `network_type: "streaming"` station configs pointing at WBRB's HLS playlists, adds `Fs42ApiBaseUrl` and `Fs42ApiKey` (never logged or exported), and adds `POST /RightBack/FieldStation42/Push` (with `dryRun` support) to create/update stations directly on FieldStation42's Station Configuration API.
- **Break-pacing & dead-air audit.** Pure-Core analyzer flagging enabled channels with empty program pools, thin filler pools, missing sign-off clips, long unbroken runs without break marks, or schedule gaps. Exposed via `GET /RightBack/Diagnostics/BreakAudit` and integrated as a non-fatal `BreakPacingAudit` check (`pass` or `warn`, never `fail`) in `POST /RightBack/Diagnostics/SelfTest`.

## 1.7.1

### Changed
- **HD CRT: SD is scaled to fill by default.** `HdCrtAvoidUpscalingSd` now defaults to `false`. 4:3 SD shows and commercials are scaled cleanly to full height with pillarbox bars on 1080i and 720p HD CRTs (never stretched). Set it to `true` to keep SD at its own size. For an HD CRT that does its own upscaling, use the `480p` mode, which outputs true 480p. The settings page now shows the box unchecked unless it is explicitly on.

### Added
- **Embedded catalog thumbnail.** `Plugin` implements `IHasThumbImage` and returns the embedded 16:9 PNG (`meta/assets/thumbnail-16x9.png`) for the Emby Plugin Catalog and the server's plugin list.

## 1.7.0

### Added
- **HD CRT stream profile.** `?profile=hd-crt` (alias `crt-hd`) on `GET /RightBack/LiveTv/stream/{channelId}` and on the native HLS playlist (`/RightBack/LiveTv/hls/{channelId}/live.m3u8`, which now also honours `?profile=crt`). It is a fixed 16:9 frame for HD CRTs on HDMI, component or an ATSC / QAM board. 4:3 pictures are pillarboxed, never stretched or cropped. Each profile has its own HLS session, and the playlist adds `profile=` to every segment line.
  - `HdCrtResolutionMode` (default `1080i`): `1080i` = 1920x1080 interlaced (top field first), 29.97 fps, H.264 Main L4.0, about 7 Mbps; `720p` = 1280x720 progressive, 59.94 fps, Main L3.2, about 5 Mbps; `480p` = 720x480 progressive, 16:9 anamorphic (SAR 32:27), 29.97 fps, Main L3.1, about 3.5 Mbps. AAC stereo 48 kHz 192 kbps.
  - `HdCrtAvoidUpscalingSd` (default `true`): a source of 576 lines or fewer is never scaled above its own size. It sits centered, with black borders, in the HD frame. Turn it off to scale SD sources up to fill the frame.
  - True interlaced 1080i is written by the software encoder (libx264). NVENC, QSV and VAAPI send 1080 at 29.97 fps progressive instead.
  - `GET /RightBack/LiveTv/Channels` adds `HdCrtStreamPath` and `HdCrtStreamUrl`. The channel bug works on this profile too (the fields are woven after the overlay).
- **GPU decode for Live TV.** `LiveTvEnableHardwareDecode` (default `true`). When the effective hardware mode is NVENC, QSV or VAAPI, the input gets `-hwaccel cuda`, `-hwaccel qsv` or `-hwaccel vaapi -hwaccel_device <LiveTvVaapiDevicePath>`. Frames come back to system memory, so the scaling, overlay and upload filters are unchanged. Software mode never gets these flags. If a segment produces no output, the stream retries with software decode and the same GPU encoder, and then with full Software (libx264).
- **GPU Filler converter.** `FillerConvertUseHardwareAccel` (default `true`). The overnight Filler compatibility converter now encodes with `h264_nvenc`, `h264_qsv` or `h264_vaapi` when `LiveTvHardwareAccelMode` resolves to a GPU (probe order NVENC, QSV, VAAPI, Software). The no-upscale and resolution rules are unchanged, remuxes never use the GPU, and a failed GPU encode is retried once with `libx264`. With no GPU it is the same `libx264` command as before.
- Settings page: new options for all four settings.

### Unchanged
- `?profile=crt` (720x480 NTSC 4:3), the default profile, and all existing settings.

## 1.6.1

### Added
- `POST /RightBack/Diagnostics/SelfTest` (admin, and only when `EnableDebugEndpoints` is on, like `/RightBack/Debug/*`; otherwise 403). It runs six fast, read-only checks inside Emby's own process and returns JSON (`overallPass`, `passedCount`, `warningCount`, `failedCount`, `durationMs`, `pluginVersion`, `serverTimeUtc`, `checks[]`):
  - `HardwareAccelProbe`: configured and effective mode, ffmpeg path, VAAPI / NVIDIA devices, detected encoders.
  - `FfmpegFiltergraphDryRun`: a 3 second null-output libx264 encode with Emby's ffmpeg. No file is written.
  - `CollectionsAndPlaylistsLoader`: the same Collection (BoxSet) and Playlist query the channel sources use, with counts and any channel source names that were not found.
  - `FillerIndexHealth`: filler clip counts (commercials, bumpers, idents, sign-offs, total).
  - `FieldStation42MountAccess`: a "Not configured" warning, or a write test with a temporary `.wbrb-selftest-<guid>.tmp` file that is deleted right away.
  - `ChannelsAndStreams`: channel, daypart and holiday preset counts, and active streams against `LiveTvMaxConcurrentStreams`.
- `scripts/live-emby-smoke.py`: a Python 3 (standard library only) smoke test you can run from any machine that can reach Emby. It runs 10 end-to-end checks (plugin loaded, HardwareAccel, Channels, Holidays, Client Lineup and TopShelf, FieldStation42 export, M3U and XMLTV, live HLS tune with MPEG-TS sync bytes, live CRT stream, server SelfTest) and exits 1 if any check fails. The API key is read from `EMBY_API_KEY` and never printed.
- 20 new unit tests (1114 in total) for the self test report, the runner and the check rules.

### Compatibility
- Nothing existing changed. The new endpoint does nothing unless `EnableDebugEndpoints` is on.
- The self test logic lives in the host-free `RightBack.Core`.

## 1.6.0

### Added
- Collection and playlist channel sources: `collectionNames`, `playlistNames` and `sourceCollectionIds` per channel. They combine with the genre, tag and studio filters, and they work in dayparts too.
- XMLTV polish: `<sub-title>` (only when it differs from the series title), `<date>`, `<rating>`, `<icon>` for channel logos (`logoUrl`) and program thumbnails, and `xmltv_ns` plus `onscreen` `<episode-num>`. A "Sign Off" category marks sign-off programs.
- Live state for clients on `/RightBack/Client/TopShelf` and `/RightBack/Client/Lineup`: `PlaybackSegmentKind`, `IsInCommercialBreak`, `SecondsUntilNextBreak`, `BreakSecondsRemaining`, `ProgramSecondsRemaining`, `ProgressPercent`, `ActiveDaypart`, `ActiveHoliday`, `MarathonEpisodeIndex`, `MarathonBlockSize`, `UpNextTitle` and `UpNextStartUtc`. It is worked out in `RightBack.Core` and is deterministic.
- Multi-clip sign-off sequences (`signOffSequence`, alias `signOffClipOrder`, up to 8 steps). The intro steps play once and the last clip loops until sign-on. With no sequence set, sign-off works exactly like v1.3.0.
- FieldStation42 exporter and sync: `GET /RightBack/LiveTv/FieldStation42/Export` (preview or one-file download) and `POST /RightBack/LiveTv/FieldStation42/Sync` (admin, `DryRun` defaults to true). It writes `station_conf` JSON, rejects unsafe file names, and never writes outside the configured folder or creates it.
- Emby catalog prep: `meta/emby-catalog-entry.json`, `docs/EMBY-CATALOG.md` and package metadata (CraZyP Productions, MIT). The plugin Id and name are unchanged.
- Settings page: per-channel sources, logo and sign-off sequence fields, and a FieldStation42 section with Preview, Dry Run and Write. Unsaved Channels JSON is kept.
- 117 new unit tests (1094 in total).

### Compatibility
- All new fields are additive. Existing channel JSON loads and saves unchanged, and no existing field in any endpoint was renamed or removed.
- The only visible XMLTV change is that `<sub-title>` is now left out when it equals the series title.
- The new logic lives in the host-free `RightBack.Core` so a Jellyfin host can reuse it.

## 1.5.0

### Added
- Multi-part episode detection ("Part 1/2", "Pt. 1/2", "(1)/(2)", "Part I/II/III", `IndexNumberEnd`) with parts kept together in order and no break between them.
- Marathon blocks: `MarathonBlockSize` / `EpisodesPerBlock` (1 to 6, default 1) globally, per channel and per daypart.
- Clock-aligned programming: `ClockAlignMinutes` (0, 15 or 30) in the `LiveTvTimeZoneId` zone, with minimum and maximum pad limits.
- Filler cooldown (`FillerCooldownCount`, `FillerCooldownMinutes`) that relaxes on small libraries, `weight:N` clip weights, era priority (`FillerEraWeight`) and bumper/ident cooldown.
- Fixed-interval breaks for unscanned episodes (`UnscannedFallbackBreakIntervalMinutes`, default off) with a minimum-duration limit.
- Holiday and seasonal overrides (global and per channel), year-wrapping ranges, priorities, classic US presets and `POST /RightBack/LiveTv/Holidays/ApplyDefaults`. Falls back to the normal library when no holiday media exists.
- New fields in XMLTV (descriptions and categories), `/RightBack/LiveTv/Channels` and `/RightBack/Client/Lineup`: `ActiveHoliday`, `HasHolidayOverrides`, `MarathonBlockSize`, `ClockAlignMinutes`, `MarathonLabel`, `MultiPartLabel`, `PadSeconds`.
- Settings page controls, a per-channel Programming row and an "Apply Classic Holiday Presets" button.
- 133 new unit tests (977 in total).

### Compatibility
- All new options default to the v1.4.0 behavior. Existing channel JSON loads and saves unchanged, and existing fields in every endpoint are untouched.
- The scheduling logic lives in the host-free `RightBack.Core` so a Jellyfin host can reuse it.

## 1.4.0
- Hardware-accelerated transcoding (VAAPI / NVENC / QSV with Software fallback) and on-screen channel bugs.
