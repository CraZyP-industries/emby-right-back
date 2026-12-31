# Old-branding and streaming channels

Present-day local channels keep their name, number, content settings, and history. Old station brands and streaming services are separate channels. The era table is `src/RightBack.Core/LiveTv/Data/station-eras.v1.json`. Another market can be added there without changing the fit code. Dates in that file come from the owner's channel plan.

## New York channels

| Number | Name | Years |
| --- | --- | --- |
| 5.1 | WNEW-TV | independent, 1958–1985 |
| 9 | Fox 5+ | from September 28, 2026, offered only when the saved name is a default |
| 9.1 | My9 | MyNetworkTV, April 4, 2006 – September 27, 2026 |
| 9.2 | UPN 9 | 1995 – January 2006 |
| 9.3 | WOR-TV | independent, 1949–1987 |
| 11.1 | WB11 | 1995–2006 |
| 11.2 | WPIX | independent, through 1994 |
| 2.1 | Paramount+ | with WCBS 2, including CBS All Access |
| 4.1 | Peacock | with WNBC 4 |
| 7.1 | Disney+ | with WABC 7 |
| 7.2 | Hulu | with WABC 7 |
| 180 | Netflix | reserved streaming block |
| 181 | Apple TV+ | reserved streaming block |
| 182 | Prime Video | reserved streaming block |
| 183 | HBO Max | reserved streaming block |

Numbers 180–199 stay reserved so moved online channels and generated channels cannot take them. Subchannels run from the newest old brand to the oldest: 9.1, then 9.2, then 9.3.

*Star Trek: Voyager* and *Star Trek: Enterprise* air on 9.2, not on 9 or 9.1. *Superman: The Animated Series* airs on 11.1, not on regular 11. *Star Trek: Prodigy* is a Paramount+ original.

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

`GET /RightBack/LiveTv/EraChannels` previews the channels that are missing. `POST /RightBack/LiveTv/EraChannels/Apply` adds them. Dry run is the default. The settings page has Preview and Add buttons for the same offer. Saved channels keep their ids and settings. A shipped lettered number is rewritten to its decimal once, as described below. A saved default My9 or `WWOR (IND)` name on channel 9 can be offered the name Fox 5+. The plugin also recognizes the numbered labels it has shipped, including `WWOR 9 (My9)`. A hand-typed name is not overwritten.

A network original with no year still airs on the matching old-branding network. First-run syndication still needs an episode air date or production year inside the era.

## Channel numbers and logos

Extra channels use channel.subchannel numbers. They sort as 9, 9.1, 9.2, 9.10, 10 on the TV guide slides, XMLTV, HDHomeRun lineup, M3U, and client endpoints. `9.10` is a different channel from `9.1`. Numbers are stored and written as text, so a comma-decimal locale cannot turn `9.1` into `9,1`.

The client lineup, XMLTV, M3U `tvg-chno`, Emby, the guide, stand-by screens, and settings all use that same number. The M3U name is the channel name. Emby shows `9.1` and `My9`.

A saved lineup that still has a shipped lettered number is rewritten once: `9A` becomes `9.1`, `9B` becomes `9.2`, and `9C` becomes `9.3`. The same A=1, B=2, C=3 rule applies to every market in the era table. Channel ids, tvg-ids, stream URLs, match overrides, station-year settings, logo keys, and favorites stay the same, including an id such as `my9-9a`. A number the owner typed is not changed. If the decimal is already used by another channel, both stay reachable and the settings page shows the conflict.

An old lettered number in a tuner address or a client lookup still finds the migrated channel. A real antenna channel numbered `9.1` is a separate tuner. The plugin does not merge it with My9 or drop either channel. In Emby they appear as two channels when both the antenna tuner and this plugin are enabled. In the plugin's combined lineup, an imported antenna channel whose major number is 1–99 keeps its own stream and is listed on the next free number outside the local block, so it does not replace My9.

Each sub-channel keeps its drawn badge. The logo key stays on the shipped letter, for example `local-wwor-9a`. Fox 5+ uses `fox-5-plus`. Built-in badges are original drawings, not real station logos.

`CustomLogoDirectory` can override a badge. File names may be the logo key, the call sign, or the channel number, for example `local-wwor-9a.png`, `9a.png`, `9.1.png`, `fox-5-plus.png`, or `180.png`.

When the filler library has station IDs or commercials tagged with the period call sign, an independent old-branding channel prefers those clips. The scheduled program's year still steers the usual era weighting.

HDHomeRun guide numbers use the decimal, and an old `/auto/v9A` address still opens the same channel. Xtream `player_api.php` still sends a whole `num`, because that field is an integer and common IPTV apps read it as one. A decimal such as `9.1` gets the next free whole number. The Xtream M3U playlist writes the decimal in `tvg-chno`.

## After an upgrade

On the first start after this change, a saved shipped lettered number is rewritten to its decimal once. Other saved channels stay as they are. Refresh the Live TV guide after that start, and again after era channels are applied.
