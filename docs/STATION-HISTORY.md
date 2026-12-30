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
| 5 | WABD / IND (1944–1945) → WABD / DuMont (1946–1955) → WABD / IND (1956–1957) → WNEW-TV / IND (1958–1985) → WNYW / FOX (1986–) |
| 7 | WJZ-TV (1948–1953) → WABC (1953–) |
| 9 | WOR-TV (1949–1986) → WWOR (1987–) |
| 11 | WPIX IND (1948–1994) → WB (1995–2005) → CW (2006–) |
| 13 | WNDT / NET (1962–1970) → WNET / PBS (1970–) |

Network labels include `NET` (National Educational Television), `Paramount` (Paramount Television Network), and `MHz Worldview`. `NET` and `MHz Worldview` are public television.

## Other built-in markets

History for the remaining 11 markets uses the same schema. Current `GET /RightBack/Lineup?Zip=...` lookups without `Year` still return the built-in present-day call signs and the corrected current affiliations. Pre-CDBS calls that were already omitted stay omitted. Affiliation years follow the bundled public station records.

### Los Angeles, CA

| Channel | Timeline |
| --- | --- |
| 2 | KTSL / DuMont (1950–1950) → KNXT / CBS (1951–1983) → KCBS / CBS (1984–) |
| 4 | KRCA / NBC (1954–1961) → KNBC / NBC (1962–) |
| 9 | KHJ-TV / IND (1948–1988) → KCAL / IND (1989–) |
| 11 | KTTV / CBS (–1950) → KTTV / DuMont (1951–1953) → KTTV / IND (1954–1985) → KTTV / FOX (1986–) |

### Chicago, IL

| Channel | Timeline |
| --- | --- |
| 32 | WFLD / IND (–1985) → WFLD / FOX (1986–) |

### Philadelphia, PA

| Channel | Timeline |
| --- | --- |
| 3 | KYW / NBC (1965–1994) → KYW / CBS (1995–) |
| 29 | WTAF / IND (–1985) → WTAF / FOX (1986–1987) → WTXF / FOX (1988–) |
| 35 | WYBE / PBS (1984–1995) → WYBE / IND (1996–2017) → WYBE / MHz Worldview (2018–2019) → WYBE / PBS (2020–) |

### Dallas-Ft. Worth, TX

| Channel | Timeline |
| --- | --- |
| 5 | WBAP-TV / NBC (1948–1973) → KXAS / NBC (1974–) |

### San Francisco-Oakland-San Jose, CA

Current built-in calls stay in the catalog. KTVU, KRON, and KNTV affiliation years are split in the bundled history. KRON is CW.

### Washington, DC

| Channel | Timeline |
| --- | --- |
| 5 | WTTG / DuMont (–1955) → WTTG / IND (1956–1985) → WTTG / FOX (1986–) |
| 9 | WTOP-TV / CBS (–1977) → WDVM-TV / CBS (1978–1985) → WUSA / CBS (1986–) |

### Houston, TX

| Channel | Timeline |
| --- | --- |
| 20 | KEON / IND (1980–1980) → KTXH / IND (1981–1994) → KTXH / UPN (1995–2005) → KTXH / MNT (2006–) |
| 26 | KRIV / IND (–1985) → KRIV / FOX (1986–) |

### Boston, MA

| Channel | Timeline |
| --- | --- |
| 7 | WNAC-TV / CBS (–1981) → WNEV-TV / CBS (1982–1989) → WHDH / CBS (1990–1994) → WHDH / NBC (1995–2016) → WHDH / IND (2017–) |
| 25 | WXNE / IND (–1986) → WFXT / FOX (1987–) |

### Atlanta, GA

| Channel | Timeline |
| --- | --- |
| 17 | WTCG / IND (–1978) → WTBS / IND (1979–2006) → WPCH / IND (2007–2022) → WPCH / CW (2023–) |
| 46 | WANX / IND (–1983) → WGNX / IND (1984–1993) → WGNX / CBS (1994–1999) → WGCL / CBS (2000–2024) → WGCL / IND (2025–) |

### Detroit, MI

| Channel | Timeline |
| --- | --- |
| 4 | WWJ-TV / NBC (–1977) → WDIV / NBC (1978–) |
| 20 | WXON / IND (–1994) → WXON / WB (1995–1996) → WDWB / WB (1997–2005) → WMYD / MNT (2006–2020) → WMYD / IND (2021–2022) → WMYD / CW (2023–2023) → WMYD / IND (2024–) |
| 62 | WGPR / IND (–1994) → WWJ / CBS (1995–) |

### Miami-Ft. Lauderdale, FL

| Channel | Timeline |
| --- | --- |
| 4 | WTVJ / CBS (–1988) → WTVJ / NBC (1989–1994) → WFOR / CBS (1995–) |
| 6 | WCIX / IND (–1985) → WCIX / FOX (1986–1988) → WCIX / CBS (1989–1994) → WTVJ / NBC (1995–) |
| 7 | WCKT / NBC (–1982) → WSVN / NBC (1983–1988) → WSVN / FOX (1989–) |
| 33 | WBFS / IND (1983–1994) → WBFS / UPN (1995–2005) → WBFS / MNT (2006–2021) → WBFS / IND (2022–2023) → WBFS / CW (2024–) |

Years are inclusive calendar years. `endYear: null` means current.
