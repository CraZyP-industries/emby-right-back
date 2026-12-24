# Historical call-sign station DB

`RightBack.Core` ships a host-free catalog of current call signs for the 12 built-in markets, plus authored public-record New York history. DMA-style integers stay the public market codes. Each market also has an additive slug such as `new-york-ny`.

Related: [data license](DATA-LICENSE.md), [Live TV and channels](LIVE-TV-AND-CHANNELS.md).

## What is bundled

- `src/RightBack.Core/Lineup/Data/station-history.v1.json` — markets, stations, history spans, and ZIP-to-market rows
- `src/RightBack.Core/Lineup/Data/zip-to-market.v1.tsv` — the same ZIP map in the existing `zip_code`, `dma_code`, `dma_description` format
- `src/RightBack.Core/Lineup/Data/county-to-market.v1.csv` — project-authored county membership used by the generator

`StationHistoryCatalog` loads the JSON once. `ZipToDmaTable.CreateDefault()` loads the starter sample ZIPs, then the bundled TSV. Starter rows win on duplicate ZIPs so `10001` and `10118` stay stable.

`ZipDmaTablePath` is still an admin override. When that file is configured, its rows replace matching ZIPs in the bundled map.

## Lineup year

`GET /RightBack/Lineup?Zip=10001` keeps present-day call signs: WCBS, WNBC, WNYW, WABC, WWOR, WPIX, WNET.

`GET /RightBack/Lineup?Zip=10001&Year=1978` switches New York channel 5 to `WNEW-TV` / `IND` and fills additive `AsOfYear`, `HistoricalCallSign`, and `HistoricalNetwork`.

Decade and era virtual channels keep their saved names until an admin applies a year:

`POST /RightBack/Lineup/ApplyYear` with `Year`, optional `Zip` or `Dma`, and `DryRun` (default `true`). Only channels with `decade` or `maxYear` are renamed. `StationAlias` / `FillerChannelKey` stay network tokens so existing filler folders keep matching. Call-sign folders still match through aliases (`wnew` ↔ `wnyw`, `wor` ↔ `wwor`, plus catalog pairs).

## New York history used in this release

| Channel | Timeline |
| --- | --- |
| 2 | WCBW (1941–1945) → WCBS (1946–) |
| 4 | WNBT (1941–1954) → WRCA-TV (1954–1960) → WNBC (1960–) |
| 5 | WABD / DuMont (1944–1958) → WNEW-TV / IND (1958–1985) → WNYW / FOX (1986–) |
| 7 | WJZ-TV (1948–1953) → WABC (1953–) |
| 9 | WOR-TV (1949–1986) → WWOR (1987–) |
| 11 | WPIX IND (1948–1994) → WB (1995–2005) → CW (2006–2024) → IND (2025–) |
| 13 | WNDT (1962–1970) → WNET / PBS (1970–) |

Other built-in markets ship current-call rows. History for those markets can be added later without changing the schema.

Years are inclusive calendar years. `endYear: null` means current.
