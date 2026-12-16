# We'll Be Right Back

An Emby server plugin that brings TV-style commercial breaks to your library and feeds them to [FieldStation42](https://github.com/shane-mason/FieldStation42).

**Status:** planning. No plugin code yet.

## Plan for the first build

### Break marks
- Create chapter/break marks stored in Emby's database, never written into media files.
- TV episodes: find natural breaks from black frames and silent gaps.
- Movies: space breaks like a TV broadcast. A longer first act, then about every 10 to 12 minutes, tighter near the end, snapped to scene cuts. Spacing is configurable.

### Filler selection
- Uses an Emby Filler library of bumps, commercials, off-air and sign-off clips. Long reels are pre-split into individual spots before import.
- Decade-matched commercials and bumps, using the media's air date or year and falling back to the nearest decade.
- No repeated spots within a break or within an hour.
- Network-matched bumps.
- Era-correct break lengths filled from that decade's commercials.

### Safety and control
- A preview report before any marks are written.
- Plugin marks are labeled, with an undo task. A snapshot of the Emby database is taken before the first write.
- Overnight, low-priority, one-at-a-time scans.

### FieldStation42 integration
- Break times feed into the weekly FieldStation42 channel build.
- API endpoints for filler clips and for a filled break (planned: `/Filler/Clips` and `/Filler/Break`).

## Later (version 2)
- Seasonal ads, time-of-day ads and audience-matched ads.

## License

MIT. See [LICENSE](LICENSE).
