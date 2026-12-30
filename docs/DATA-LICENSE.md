# Station and ZIP dataset license

The historical call-sign catalog and ZIP-to-market map shipped with We'll Be Right Back are MIT-clean. They use only public-domain United States government data and original compilation in this repository.

## Sources

| File | Source | License | Retrieved |
| --- | --- | --- | --- |
| `src/RightBack.Core/Lineup/Data/zip-to-market.v1.tsv` | US Census 2020 ZCTA-to-county relationship file `tab20_zcta520_county20_natl.txt`, joined to the project county map below | US government work, public domain | 2026-12-24 |
| `src/RightBack.Core/Lineup/Data/county-to-market.v1.csv` | Project-authored county FIPS membership for the 12 built-in markets, using Census county names | Original compilation in this repository | 2026-12-24 |
| `src/RightBack.Core/Lineup/Data/station-history.v1.json` | Project-authored call-sign and affiliation history for the 12 built-in markets; current call signs from the built-in lineups; FCC LMS `facility.dat` for facility ids, current call signs, and community of license; FCC CDBS `call_sign_history.dat`, FCC LMS facility history, FCC history cards, FCC 92D-40, FCC 95-469, and the FCC significantly viewed list for historical call letters and selected affiliation years. Some corrected rows also store a public article URL as a fact citation. The dataset does not copy article text. | Project-authored rows: original compilation. FCC records: US government work, public domain. Cited article URLs are references, not copied prose. | 2026-12-24 |

Census download used:

- https://www2.census.gov/geo/docs/maps-data/data/rel2020/zcta520/tab20_zcta520_county20_natl.txt
- https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2020_Gazetteer/2020_Gaz_counties_national.zip

FCC LMS download used:

- Daily `facility.zip` from `https://enterpriseefiling.fcc.gov/dataentry/api/download/dbfile/{date}/facility.zip` (2026-12-24)
- Fallback: `https://enterpriseefiling.fcc.gov/dataentry/api/download/dbfile/facility.zip`

The LMS `nielsen_dma_rank` column is ignored. Market codes are the project's existing DMA-style integers (501, 803, …), not a Nielsen assignment table.

## What is excluded

These datasets are not used and must not be copied into this repository:

- Nielsen DMA shapefiles, ZIP-to-DMA products, and any table copied from a Nielsen publication
- RabbitEars.info scrapes or exports
- Commercial station databases

## ZIP assignment rule

1. Read each Census ZCTA and the counties it overlaps.
2. Keep the county with the largest `AREALAND_PART`. Ties take the lower county FIPS.
3. Look up that county in `county-to-market.v1.csv`.
4. If the county is listed, emit `zip_code`, `market_code`, `market_name`.

A county belongs to a market when the built-in `LineupResolver` list already covers that city, using Census county names. Border counties are explicit rows in the county map. The bundled ZIP map covers the 12 built-in markets only. Other US ZIPs stay unresolved unless an admin file at `ZipDmaTablePath` supplies them.

ZIP `10118` is in the starter sample table and is not a Census 2020 ZCTA. `ZipToDmaTable.CreateDefault()` keeps starter rows when the bundled map has no matching ZCTA.

## Reproduce

```bash
python3 tools/generate-zip-market-map.py
```

Optional local inputs:

```bash
python3 tools/generate-zip-market-map.py \
  --census-zcta /path/to/tab20_zcta520_county20_natl.txt \
  --lms-facility /path/to/facility.dat
```

The script writes `station-history.v1.json` and `zip-to-market.v1.tsv`. Cached downloads go in `.cache/station-db/`, which is gitignored.

See also [Station history](STATION-HISTORY.md).
