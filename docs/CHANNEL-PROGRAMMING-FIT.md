# Channel programming fit

Virtual channels used to shuffle whatever the genre filter (or the whole library) returned. Local stations created by the setup wizard had no genre filter and `fallbackToAllWhenEmpty: true`, so WNET 13 could air *Hercules* and Disney Channel could air *Star Trek: Lower Decks*. Cable presets also fell back to the unfiltered library when a genre list matched nothing.

Programming fit now runs after the existing genre / tag / studio / keyword filters. The XMLTV guide and the live stream both go through `VirtualChannelScheduler.BuildSchedule`, so they stay in agreement.

These rules apply by **network affiliation**, not by New York call signs. `WNET (PBS)`, `KERA (PBS)`, and a custom-market `KXYZ (PBS)` are all PBS. Affiliation is read from `stationAlias`, a `(NETWORK)` suffix in the channel name, a cable preset id, then the call sign.

Generic channels such as `101 WBRB Classic TV` and `102 WBRB Movie Night` keep the previous library-wide behavior.

## Rules

1. **Network primetime** stays on the network that first aired it. *The X-Files* is FOX only. *Night Court* is NBC only. *Full House* is ABC only. *Star Trek* (1966) is NBC only. A show that originally ran on more than one network may air on each of those networks: *Leave It to Beaver* on CBS and ABC, *Family Matters* and *Step by Step* on ABC and CBS, *Alfred Hitchcock Presents* on CBS and NBC.
2. **First-run syndication** (*Hercules*, *Xena*, *Star Trek: The Next Generation*) may air on any commercial channel: network affiliates, independents, and genre cable. It does not air on PBS.
3. **PBS** airs only PBS-appropriate shows: titles in the public-television catalog, or items whose studio/network is PBS. Syndicated commercial shows and other networks' primetime shows are excluded. A channel labeled `NET` or `MHz Worldview` gets the same public-television protection: no normal commercials and no ordinary network shows. `Paramount` is the historical Paramount Television Network, not Paramount+.
4. **Cable and premium originals** stay on cable. They do not air on local broadcast channels, including network affiliates and independents. *Boardwalk Empire* and *Tales from the Crypt* are HBO. *Teen Wolf* (2011) is MTV. *Nickelodeon Arcade* is Nickelodeon. *Batman: The Brave and the Bold* is Cartoon Network. Those titles can still run on a cable channel they fit. *Star Trek: Prodigy* is a Paramount+ original.
5. **Streaming originals** appear only on a channel of the owning brand. *Star Trek: Lower Decks* is a Paramount+ original and does not air on Disney Channel or on a local broadcast channel. Disney+ originals may air on Disney Channel.
6. **Cable** keeps its genre filter and then applies brand fit. Kids and music brands (Disney Channel, Nickelodeon, Cartoon Network, MTV, VH1) play their own originals. Other cable channels may play fitting genre titles that are not another kids/music brand's exclusive.

`fallbackToAllWhenEmpty` can still widen a genre miss, but programming fit then removes unfitting titles. A branded channel never borrows an unfitting show to fill time. If only a few fitting items exist, the scheduler repeats those items. `GET /RightBack/LiveTv/Channels` reports `FittingItemCount`, `ThinProgramming` (fewer than 8 fitting items), and `ProgrammingBrand`. The debug log also warns when a channel is thin.

### UPN and The WB

UPN and The WB no longer exist. Their successor brand is **The CW**, which inherited both networks in 2006. A CW affiliate may air UPN originals (*Star Trek: Voyager*, *Star Trek: Enterprise*) and WB originals (*Superman: The Animated Series*).

In New York, those originals air on the old-branding channels for the years those stations carried the networks: UPN originals on **9B UPN 9**, and WB originals on **11A WB11**. Present-day WPIX 11 is CW, so CW originals and the CW successor titles may air there, along with first-run syndication. Regular channel 9 stays **Fox 5+**, with **9A My9**, **9B UPN 9**, and **9C WOR-TV**. Fox 5+ and other independents do not inherit UPN or WB.

### Year-ambiguous titles

Catalog lookup uses `ProductionYear` when a title was reused. *Teen Wolf* (2011) is MTV; the 1986 animated series is first-run syndication. *The Addams Family* (1964) and the 1992 animated series are both ABC. *Muppet Babies* (1984) is CBS; the 2018 revival is Disney Channel. *DuckTales* (1987) is Disney Afternoon syndication and may also air on Disney Channel. If the year is missing, the earliest catalogued incarnation is used.

### Zero fitting items

A branded channel never borrows an unfitting show. A branded channel with zero fitting items stays in the lineup and plays a stand-by screen until the library has at least one fitting title. This includes PBS in every market, including `WNET (PBS)`, `KERA (PBS)`, and a custom-market `KXYZ (PBS)`, and other branded channels such as VH1. The same rule covers era and streaming channels that are below their minimum.

- The channel stays in the M3U, XMLTV guide, Client/Lineup, HDHomeRun lineup, and Xtream catalog.
- The guide lists continuous `Off Air` entries, with no holes.
- A tune plays a cached stand-by screen instead of HTTP 404. Modern, cable, PBS, and streaming channels show technical difficulties. Old-branding channels show an original off-air card. The screen includes the channel number and name, with silent audio.
- `Hide empty channels` is off by default. When it is on, those channels are left out of client lineups, and a direct tune returns HTTP 404.
- The saved channel config is not deleted or disabled. The id, number, and other settings stay the same.
- `GET /RightBack/LiveTv/Channels` lists the channel with `Enabled` true, `FittingItemCount` 0, and `AvailabilityReason` `no fitting PBS programming`, `no fitting programming`, or `needs more media`. The settings page lists each empty channel and that reason.

When enough fitting content arrives, the same channel returns to real programming on its original number, without a restart.

## PBS breaks

PBS does not play regular commercials. Breaks and pads use, in order:

1. Station IDs and PBS-style promos for that station
2. Underwriting spots (clip name, path, or tag mentions underwriting, "viewers like you", "brought to you", or "funding for")
3. A neutral fallback: any station ID, promo, or bumper in the Filler library

If none of those exist, the break is skipped and the program continues. That avoids dead air. Between programs, PBS still uses station IDs when `enableIdents` is on.

## Missing or unknown metadata

Origin is resolved in this order:

1. Built-in title catalog, after normalizing punctuation (`Xena Warrior Princess` = `Xena: Warrior Princess`) and matching `ProductionYear` when the title is reused
2. Provider ids, used only as a local match key
3. Every studio / network name together with the air year. List order is ignored. A network cannot be the origin if it did not exist at premiere.
4. Unknown

An unknown series stays off every branded channel and appears on the needs-a-channel list. A theatrical movie usually has no first-aired network. That is not a mismatch. An unknown movie may air on a movie channel, and on an independent channel that carries movies, such as Fox 5+ set to Mixed. It does not fill a network affiliate, PBS, kids, music, or streaming channel for that reason. A TV movie or special with a known network still follows that network. A movie that now has a home is not listed as needing a channel. An owner choice wins and survives a rescan. See [Automatic channel matching](CHANNEL-MATCHING.md).

A catalogued primetime, streaming, or PBS title stays classified even when studio metadata is missing.

## Adjusting the rules

Edit `src/RightBack.Core/LiveTv/SeriesOriginCatalog.cs`:

- Add or move titles in the catalog tables
- Add studio-to-brand maps
- Change kids/music brand families in `ChannelProgrammingFit`

Keep Emby and Jellyfin on the same Core rules. After an upgrade, restart the server (or save plugin settings) so the in-memory guide cache rebuilds. Then refresh the Live TV guide in Emby or Jellyfin. `LiveTvGuideAutoRefresh` (default true) also queues a host guide refresh when the imported listings no longer match the live schedule.

## After an upgrade

The schedule is not stored as a file. On plugin start the guide cache is empty, so the next guide, channel list, or tune rebuilds every enabled channel from the current library using these rules. Refresh the host Live TV guide if the previous listings are still showing.
