# Historical call-sign station DB

`RightBack.Core` ships a host-free catalog of current call signs for the 12 built-in markets, plus authored public-record call-sign and affiliation history. DMA-style integers stay the public market codes. Each market also has an additive slug such as `new-york-ny`.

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

## Other built-in markets

History for the remaining 11 markets uses the same schema. Current `GET /RightBack/Lineup?Zip=...` lookups without `Year` still return the built-in present-day call signs. Pre-CDBS calls and affiliation-switch years that were not confirmed from FCC records are omitted.

### Los Angeles, CA

| Channel | Timeline |
| --- | --- |
| 2 | KTSL / CBS (1950–1960) → KNXT / CBS (1961–1983) → KCBS / CBS (1984–) |
| 4 | KRCA / NBC (1954–1961) → KNBC / NBC (1962–) |
| 9 | KHJ-TV / IND (1948–1988) → KCAL / IND (1989–) |
| 11 | KTTV / IND (–1985) → KTTV / FOX (1986–) |

### Chicago, IL

| Channel | Timeline |
| --- | --- |
| 32 | WFLD / IND (–1985) → WFLD / FOX (1986–) |

### Philadelphia, PA

| Channel | Timeline |
| --- | --- |
| 3 | KYW / CBS (1965–) |
| 29 | WTAF / IND (–1987) → WTXF / FOX (1988–) |
| 35 | WYBE / PBS (1984–) |

### Dallas-Ft. Worth, TX

| Channel | Timeline |
| --- | --- |
| 5 | WBAP-TV / NBC (1948–1973) → KXAS / NBC (1974–) |

### San Francisco-Oakland-San Jose, CA

Current built-in calls stay in the catalog. Historical affiliation years for KTVU, KRON, and KNTV were not split.

### Washington, DC

| Channel | Timeline |
| --- | --- |
| 5 | WTTG / IND (–1985) → WTTG / FOX (1986–) |
| 9 | WTOP-TV / CBS (–1977) → WDVM-TV / CBS (1978–1985) → WUSA / CBS (1986–) |

### Houston, TX

| Channel | Timeline |
| --- | --- |
| 20 | KEON / IND (1980) → KTXH / MNT (1981–) |
| 26 | KRIV / IND (–1985) → KRIV / FOX (1986–) |

### Boston, MA

| Channel | Timeline |
| --- | --- |
| 7 | WNAC-TV / CBS (–1981) → WNEV-TV / CBS (1982–1989) → WHDH / IND (1990–) |
| 25 | WXNE / IND (–1986) → WFXT / FOX (1987–) |

### Atlanta, GA

| Channel | Timeline |
| --- | --- |
| 17 | WTCG / IND (–1978) → WTBS / IND (1979–2006) → WPCH / IND (2007–) |
| 46 | WANX / IND (–1983) → WGNX / IND (1984–1999) → WGCL / CBS (2000–) |

### Detroit, MI

| Channel | Timeline |
| --- | --- |
| 4 | WWJ-TV / NBC (–1977) → WDIV / NBC (1978–) |
| 20 | WXON / IND (–1996) → WDWB / IND (1997–2005) → WMYD / MNT (2006–) |
| 62 | WGPR / IND (–1994) → WWJ / CBS (1995–) |

### Miami-Ft. Lauderdale, FL

| Channel | Timeline |
| --- | --- |
| 4 | WTVJ / NBC (–1994) → WFOR / CBS (1995–) |
| 6 | WCIX / IND (–1994) → WTVJ / NBC (1995–) |
| 7 | WCKT / NBC (–1982) → WSVN / FOX (1983–) |
| 33 | WBFS / MNT (1983–) |

Years are inclusive calendar years. `endYear: null` means current.
