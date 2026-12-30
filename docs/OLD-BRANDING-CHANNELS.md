# Old-branding and streaming channels

Present-day local channels keep their name, number, content settings, and history. Old station brands and streaming services are separate channels. The era table is `src/RightBack.Core/LiveTv/Data/station-eras.v1.json`. Another market can be added there without changing the fit code. Dates in that file come from the owner's channel plan.

## New York channels

| Number | Name | Years |
| --- | --- | --- |
| 5A | WNEW-TV | independent, 1958–1985 |
| 9 | Fox 5+ | from September 28, 2026, offered only when the saved name is a default |
| 9A | My9 | MyNetworkTV, April 4, 2006 – September 27, 2026 |
| 9B | UPN 9 | 1995 – January 2006 |
| 9C | WOR-TV | independent, 1949–1987 |
| 11A | WB11 | 1995–2006 |
| 11B | WPIX | independent, through 1994 |
| 2A | Paramount+ | with WCBS 2, including CBS All Access |
| 4A | Peacock | with WNBC 4 |
| 7A | Disney+ | with WABC 7 |
| 7B | Hulu | with WABC 7 |
| 180 | Netflix | reserved streaming block |
| 181 | Apple TV+ | reserved streaming block |
| 182 | Prime Video | reserved streaming block |
| 183 | HBO Max | reserved streaming block |

Numbers 180–199 stay reserved so moved online channels and generated channels cannot take them. Letters run from the newest old brand to the oldest.

*Star Trek: Voyager* and *Star Trek: Enterprise* air on 9B, not on 9 or 9A. *Superman: The Animated Series* airs on 11A, not on regular 11. *Star Trek: Prodigy* is a Paramount+ original.

## Programming

- Network originals stay on their own network and era.
- First-run syndication airs on an old-branding channel only when the episode aired in those years. The episode air date is used when the library has one; otherwise the production year is used.
- Movies may be no newer than the era.
- Other networks' primetime reruns do not go on independent old-branding channels.
- *Hercules*, *Xena*, and similar first-run syndication stay on the regular commercial channels.
- Fox 5+ is not channel 5 and not the FOX network. *The X-Files* stays on WNYW 5.
- My9 uses the same era and threshold rules. A movies-only library is fine when it meets the threshold.

A sub-channel stays in the lineup and plays a stand-by screen until it has at least 8 fitting items and 12 hours of runtime. It returns to real programming on the same number. A PBS channel with no fitting title does the same. `Hide empty channels` can hide them instead. With Automatic, an old-branding channel uses the start year of its branding range, even when that range later crosses into another period. The year ranges are in [Live TV and channels](LIVE-TV-AND-CHANNELS.md).

## Offer without rewriting

`GET /RightBack/LiveTv/EraChannels` previews the channels that are missing. `POST /RightBack/LiveTv/EraChannels/Apply` adds them. Dry run is the default. The settings page has Preview and Add buttons for the same offer. Saved channels keep their ids, numbers, and settings. A saved default My9 or `WWOR (IND)` name on channel 9 can be offered the name Fox 5+. The plugin also recognizes the numbered labels it has shipped, including `WWOR 9 (My9)`. A hand-typed name is not overwritten.

A network original with no year still airs on the matching old-branding network. First-run syndication still needs an episode air date or production year inside the era.

## Channel numbers and logos

Lettered numbers such as `9A` are local channels. They sort as 9, 9A, 9B, 10 on the TV guide slides, XMLTV, HDHomeRun lineup, and client endpoints. Emby's M3U parser keeps `tvg-chno` only when the value is numeric, so a lettered number is published to Emby as a decimal beside the main channel: 9A as 9.1, 9B as 9.2, 9C as 9.3. The M3U name still starts with the lettered number, for example `9A My9`. The saved number and the plugin client lineup stay `9A`. Each sub-channel has its own logo key, for example `local-wwor-9a`. Fox 5+ uses `fox-5-plus`. Built-in badges are original drawings, not real station logos.

`CustomLogoDirectory` can override a badge. File names may be the logo key, the call sign, or the channel number, for example `local-wwor-9a.png`, `9a.png`, `fox-5-plus.png`, or `180.png`.

When the filler library has station IDs or commercials tagged with the period call sign, an independent old-branding channel prefers those clips. The scheduled program's year still steers the usual era weighting.

HDHomeRun guide numbers keep a trailing letter. Xtream still publishes whole numbers, so a lettered channel may be given the next free whole number.

## After an upgrade

Existing lineups are unchanged until the era channels are applied. Refresh the Live TV guide after applying them.
