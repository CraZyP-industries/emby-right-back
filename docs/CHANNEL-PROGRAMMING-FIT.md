# Channel programming fit

Virtual channels used to shuffle whatever the genre filter (or the whole library) returned. Local stations created by the setup wizard had no genre filter and `fallbackToAllWhenEmpty: true`, so WNET 13 could air *Hercules* and Disney Channel could air *Star Trek: Lower Decks*. Cable presets also fell back to the unfiltered library when a genre list matched nothing.

Programming fit now runs after the existing genre / tag / studio / keyword filters. The XMLTV guide and the live stream both go through `VirtualChannelScheduler.BuildSchedule`, so they stay in agreement.

These rules apply by **network affiliation**, not by New York call signs. `WNET (PBS)`, `KERA (PBS)`, and a custom-market `KXYZ (PBS)` are all PBS. Affiliation is read from `stationAlias`, a `(NETWORK)` suffix in the channel name, a cable preset id, then the call sign.

Generic channels such as `101 WBRB Classic TV` and `102 WBRB Movie Night` keep the previous library-wide behavior.

## Rules

1. **Network primetime** stays on the network that first aired it. *The X-Files* is FOX only. *Night Court* is NBC only. *Full House* is ABC only.
2. **First-run syndication** (*Hercules*, *Xena*, *Star Trek: The Next Generation*) may air on any commercial channel: network affiliates, independents, and genre cable. It does not air on PBS.
3. **PBS** airs only PBS-appropriate shows: titles in the public-television catalog, or items whose studio/network is PBS. Syndicated commercial shows and other networks' primetime shows are excluded.
4. **Cable** keeps its genre filter and then applies brand fit. Kids and music brands (Disney Channel, Nickelodeon, Cartoon Network, MTV, VH1) play their own originals. Other cable channels may play fitting genre titles that are not another kids/music brand's exclusive.
5. **Streaming originals** appear only on a channel of the owning brand. *Star Trek: Lower Decks* is a Paramount+ original and does not air on Disney Channel. Disney+ originals may air on Disney Channel.

`fallbackToAllWhenEmpty` can still widen a genre miss, but programming fit then removes unfitting titles. A branded channel never borrows an unfitting show to fill time. If only a few fitting items exist, the scheduler repeats those items. `GET /RightBack/LiveTv/Channels` reports `FittingItemCount`, `ThinProgramming` (fewer than 8 fitting items), and `ProgrammingBrand`. The debug log also warns when a channel is thin.

## PBS breaks

PBS does not play regular commercials. Breaks and pads use, in order:

1. Station IDs and PBS-style promos for that station
2. Underwriting spots (clip name, path, or tag mentions underwriting, "viewers like you", "brought to you", or "funding for")
3. A neutral fallback: any station ID, promo, or bumper in the Filler library

If none of those exist, the break is skipped and the program continues. That avoids dead air. Between programs, PBS still uses station IDs when `enableIdents` is on.

## Missing or unknown metadata

Origin is resolved in this order:

1. Built-in title catalog, after normalizing punctuation (`Xena Warrior Princess` = `Xena: Warrior Princess`)
2. Studio / network names on the episode or series
3. Unknown

Unknown titles:

- **PBS:** rejected. A missing studio tag is not treated as public television.
- **Disney Channel and other kids/music brands:** rejected, so an untagged sitcom cannot land on Disney.
- **Network affiliates and independents:** allowed as possible syndication, unless the catalog or a studio name already identified a different origin.
- **Genre cable** (TV Land, USA, and similar): allowed when the existing genre filter matches.

A catalogued primetime, streaming, or PBS title stays classified even when studio metadata is missing.

## Adjusting the rules

Edit `src/RightBack.Core/LiveTv/SeriesOriginCatalog.cs`:

- Add or move titles in the catalog tables
- Add studio-to-brand maps
- Change kids/music brand families in `ChannelProgrammingFit`

Keep Emby and Jellyfin on the same Core rules. After an upgrade, restart the server (or save plugin settings) so the in-memory guide cache rebuilds. Then refresh the Live TV guide in Emby or Jellyfin. `LiveTvGuideAutoRefresh` (default true) also queues a host guide refresh when the imported listings no longer match the live schedule.

## After an upgrade

The schedule is not stored as a file. On plugin start the guide cache is empty, so the next guide, channel list, or tune rebuilds every enabled channel from the current library using these rules. Refresh the host Live TV guide if the previous listings are still showing.
