#!/usr/bin/env python3
"""Generate the MIT-clean ZIP-to-market map and station-history dataset.

Sources (public domain / project-authored only):
  * US Census 2020 ZCTA-to-county relationship file
  * US Census 2020 county gazetteer (county names / FIPS)
  * FCC LMS facility.dat (facility id, call sign, community of license)
  * Project-authored county-to-market membership
  * Project-authored call-sign and affiliation history for the 12 built-in markets

This script never reads Nielsen, RabbitEars, or other proprietary tables.
The LMS nielsen_dma_rank column is ignored on purpose.

Usage:
  python3 tools/generate-zip-market-map.py
  python3 tools/generate-zip-market-map.py --census-zcta PATH --lms-facility PATH
"""
from __future__ import annotations

import argparse
import csv
import datetime as dt
import io
import json
import os
import sys
import urllib.request
import zipfile
from collections import defaultdict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from station_history_spans import HISTORY

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
DATA_DIR = os.path.join(ROOT, "src", "RightBack.Core", "Lineup", "Data")
CACHE_DIR = os.path.join(ROOT, ".cache", "station-db")

CENSUS_ZCTA_URL = (
    "https://www2.census.gov/geo/docs/maps-data/data/rel2020/zcta520/"
    "tab20_zcta520_county20_natl.txt"
)
CENSUS_COUNTY_URL = (
    "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2020_Gazetteer/"
    "2020_Gaz_counties_national.zip"
)
LMS_FACILITY_URL = (
    "https://enterpriseefiling.fcc.gov/dataentry/api/download/dbfile/"
    "Current_LMS_Dump.zip"
)
LMS_FACILITY_DAILY_URL = (
    "https://enterpriseefiling.fcc.gov/dataentry/api/download/dbfile/"
    "{date}/facility.zip"
)

MARKETS = [
    (501, "New York, NY", "new-york-ny"),
    (803, "Los Angeles, CA", "los-angeles-ca"),
    (602, "Chicago, IL", "chicago-il"),
    (504, "Philadelphia, PA", "philadelphia-pa"),
    (623, "Dallas-Ft. Worth, TX", "dallas-ft-worth-tx"),
    (807, "San Francisco-Oakland-San Jose, CA", "san-francisco-oakland-san-jose-ca"),
    (511, "Washington, DC", "washington-dc"),
    (618, "Houston, TX", "houston-tx"),
    (506, "Boston, MA", "boston-ma"),
    (524, "Atlanta, GA", "atlanta-ga"),
    (505, "Detroit, MI", "detroit-mi"),
    (528, "Miami-Ft. Lauderdale, FL", "miami-ft-lauderdale-fl"),
]

# Current built-in lineups. Virtual channel numbers match LineupResolver.BuiltInStations.
CURRENT = {
    501: [("2", "WCBS", "CBS"), ("4", "WNBC", "NBC"), ("5", "WNYW", "FOX"), ("7", "WABC", "ABC"),
          ("9", "WWOR", "IND"), ("11", "WPIX", "CW"), ("13", "WNET", "PBS")],
    803: [("2", "KCBS", "CBS"), ("4", "KNBC", "NBC"), ("5", "KTLA", "CW"), ("7", "KABC", "ABC"),
          ("9", "KCAL", "IND"), ("11", "KTTV", "FOX"), ("13", "KCOP", "MNT")],
    602: [("2", "WBBM", "CBS"), ("5", "WMAQ", "NBC"), ("7", "WLS", "ABC"),
          ("9", "WGN", "CW"), ("11", "WTTW", "PBS"), ("32", "WFLD", "FOX")],
    504: [("3", "KYW", "CBS"), ("6", "WPVI", "ABC"), ("10", "WCAU", "NBC"),
          ("17", "WPHL", "CW"), ("29", "WTXF", "FOX"), ("35", "WYBE", "PBS")],
    623: [("4", "KDFW", "FOX"), ("5", "KXAS", "NBC"), ("8", "WFAA", "ABC"),
          ("11", "KTVT", "CBS"), ("13", "KERA", "PBS")],
    807: [("2", "KTVU", "FOX"), ("4", "KRON", "CW"), ("5", "KPIX", "CBS"),
          ("7", "KGO", "ABC"), ("9", "KQED", "PBS"), ("11", "KNTV", "NBC")],
    511: [("4", "WRC", "NBC"), ("5", "WTTG", "FOX"), ("7", "WJLA", "ABC"),
          ("9", "WUSA", "CBS"), ("20", "WDCA", "MNT"), ("26", "WETA", "PBS")],
    618: [("2", "KPRC", "NBC"), ("8", "KUHT", "PBS"), ("11", "KHOU", "CBS"),
          ("13", "KTRK", "ABC"), ("20", "KTXH", "MNT"), ("26", "KRIV", "FOX")],
    506: [("4", "WBZ", "CBS"), ("5", "WCVB", "ABC"), ("7", "WHDH", "IND"),
          ("25", "WFXT", "FOX"), ("38", "WSBK", "IND"), ("44", "WGBX", "PBS")],
    524: [("2", "WSB", "ABC"), ("5", "WAGA", "FOX"), ("8", "WGTV", "PBS"),
          ("11", "WXIA", "NBC"), ("17", "WPCH", "CW"), ("46", "WGCL", "IND")],
    505: [("2", "WJBK", "FOX"), ("4", "WDIV", "NBC"), ("7", "WXYZ", "ABC"),
          ("20", "WMYD", "IND"), ("56", "WTVS", "PBS"), ("62", "WWJ", "CBS")],
    528: [("2", "WPBT", "PBS"), ("4", "WFOR", "CBS"), ("6", "WTVJ", "NBC"),
          ("7", "WSVN", "FOX"), ("10", "WPLG", "IND"), ("33", "WBFS", "CW")],
}

# Project-authored public-record New York history. Years are inclusive.
NY_HISTORY = {
    "2": [
        {"callSign": "WCBW", "network": "CBS", "startYear": 1941, "endYear": 1945, "source": "project-authored",
         "notes": "CBS New York television service before the WCBS-TV call."},
        {"callSign": "WCBS", "network": "CBS", "startYear": 1946, "endYear": None, "source": "fcc-lms",
         "notes": "FCC call sign WCBS-TV; display call WCBS matches the built-in lineup."},
    ],
    "4": [
        {"callSign": "WNBT", "network": "NBC", "startYear": 1941, "endYear": 1954, "source": "project-authored"},
        {"callSign": "WRCA-TV", "network": "NBC", "startYear": 1954, "endYear": 1960, "source": "project-authored"},
        {"callSign": "WNBC", "network": "NBC", "startYear": 1960, "endYear": None, "source": "fcc-lms"},
    ],
    "5": [
        {"callSign": "WABD", "network": "IND", "startYear": 1944, "endYear": 1945, "source": "project-authored",
         "notes": "Historical call sign and network facts: https://en.wikipedia.org/wiki/WNYW"},
        {"callSign": "WABD", "network": "DuMont", "startYear": 1946, "endYear": 1955, "source": "project-authored",
         "notes": "Historical call sign and network facts: https://en.wikipedia.org/wiki/WNYW"},
        {"callSign": "WABD", "network": "IND", "startYear": 1956, "endYear": 1957, "source": "project-authored",
         "notes": "Historical call sign and network facts: https://en.wikipedia.org/wiki/WNYW"},
        {"callSign": "WNEW-TV", "network": "IND", "startYear": 1958, "endYear": 1985, "source": "project-authored"},
        {"callSign": "WNYW", "network": "FOX", "startYear": 1986, "endYear": None, "source": "fcc-lms"},
    ],
    "7": [
        {"callSign": "WJZ-TV", "network": "ABC", "startYear": 1948, "endYear": 1953, "source": "project-authored"},
        {"callSign": "WABC", "network": "ABC", "startYear": 1953, "endYear": None, "source": "fcc-lms"},
    ],
    "9": [
        {"callSign": "WOR-TV", "network": "IND", "startYear": 1949, "endYear": 1986, "source": "project-authored",
         "notes": "WOR-TV New York. Community of license later moved to Secaucus, NJ. Call letters changed in 1987."},
        {"callSign": "WWOR", "network": "IND", "startYear": 1987, "endYear": 1994, "source": "project-authored",
         "notes": "WWOR independent years before the UPN affiliation."},
        {"callSign": "WWOR", "network": "UPN", "startYear": 1995, "endYear": 2005, "source": "project-authored",
         "notes": "UPN affiliation. The owner's plan dates UPN 9 from 1995 to January 2006; this year table keeps 2006 with the following brand."},
        {"callSign": "WWOR", "network": "MNT", "startYear": 2006, "endYear": 2026, "source": "project-authored",
         "notes": "MyNetworkTV / My9. The owner's plan dates My9 from April 4, 2006 to September 27, 2026."},
        {"callSign": "WWOR", "network": "IND", "startYear": 2027, "endYear": None, "source": "project-authored",
         "notes": "Present-day built-in lineup still lists WWOR as IND. Fox 5+ is a channel brand from September 28, 2026, not the FOX network."},
    ],
    "11": [
        {"callSign": "WPIX", "network": "IND", "startYear": 1948, "endYear": 1994, "source": "project-authored"},
        {"callSign": "WPIX", "network": "WB", "startYear": 1995, "endYear": 2005, "source": "project-authored",
         "notes": "The WB affiliation span."},
        {"callSign": "WPIX", "network": "CW", "startYear": 2006, "endYear": None, "source": "project-authored",
         "notes": "Historical call sign and network facts: https://en.wikipedia.org/wiki/WPIX"},
    ],
    "13": [
        {"callSign": "WNDT", "network": "NET", "startYear": 1962, "endYear": 1970, "source": "project-authored",
         "notes": "Historical call sign and network facts: https://en.wikipedia.org/wiki/WNET"},
        {"callSign": "WNET", "network": "PBS", "startYear": 1970, "endYear": None, "source": "fcc-lms"},
    ],
}


def download(url: str, dest: str) -> None:
    os.makedirs(os.path.dirname(dest), exist_ok=True)
    print("Downloading", url, "->", dest, file=sys.stderr)
    urllib.request.urlretrieve(url, dest)


def ensure_census_zcta(path: str | None) -> str:
    if path:
        return path
    dest = os.path.join(CACHE_DIR, "tab20_zcta520_county20_natl.txt")
    if not os.path.exists(dest):
        download(CENSUS_ZCTA_URL, dest)
    return dest


def ensure_lms_facility(path: str | None) -> str:
    if path:
        return path
    dest = os.path.join(CACHE_DIR, "lms-facility.dat")
    if os.path.exists(dest):
        return dest
    today = dt.date.today().isoformat()
    zip_path = os.path.join(CACHE_DIR, "lms-facility.zip")
    try:
        download(LMS_FACILITY_DAILY_URL.format(date=today), zip_path)
    except Exception:
        download(
            "https://enterpriseefiling.fcc.gov/dataentry/api/download/dbfile/facility.zip",
            zip_path,
        )
    with zipfile.ZipFile(zip_path) as zf:
        name = next(n for n in zf.namelist() if n.endswith("facility.dat"))
        with zf.open(name) as src, open(dest, "wb") as out:
            out.write(src.read())
    return dest


def load_county_markets(path: str) -> dict[str, tuple[int, str]]:
    mapping = {}
    with open(path, newline="", encoding="utf-8") as f:
        for row in csv.DictReader(f):
            fips = row["county_fips"].strip().zfill(5)
            mapping[fips] = (int(row["market_code"]), row["market_name"].strip())
    return mapping


def assign_zcta_counties(zcta_path: str) -> dict[str, str]:
    """Map each ZCTA to the county with the largest land-area overlap."""
    best: dict[str, tuple[int, str]] = {}
    with open(zcta_path, encoding="utf-8") as f:
        header = f.readline().rstrip("\n").split("|")
        idx = {name: i for i, name in enumerate(header)}
        for line in f:
            cols = line.rstrip("\n").split("|")
            zcta = cols[idx["GEOID_ZCTA5_20"]].strip()
            county = cols[idx["GEOID_COUNTY_20"]].strip()
            if not zcta or not county:
                continue
            try:
                land = int(cols[idx["AREALAND_PART"]] or "0")
            except ValueError:
                land = 0
            prev = best.get(zcta)
            if prev is None or land > prev[0] or (land == prev[0] and county < prev[1]):
                best[zcta] = (land, county)
    return {z: county for z, (_, county) in best.items()}


def load_lms_facilities(path: str) -> dict[str, dict]:
    """Index licensed DTV facilities by stripped call sign. Ignores nielsen_dma_rank."""
    found: dict[str, dict] = {}
    with open(path, encoding="utf-8", errors="replace") as f:
        header = f.readline().rstrip("\n").rstrip("^").rstrip("|").split("|")
        idx = {name: i for i, name in enumerate(header)}
        for line in f:
            cols = line.rstrip("\n").rstrip("^").rstrip("|").split("|")
            if len(cols) <= idx.get("facility_id", 0):
                continue
            def col(name: str) -> str:
                i = idx.get(name)
                return cols[i].strip() if i is not None and i < len(cols) else ""
            service = col("service_code").upper()
            if service not in {"DTV", "TV", "DTS"}:
                continue
            status = col("facility_status").upper()
            if status and status not in {"LICEN", "LICSL"}:
                continue
            call = col("callsign").upper()
            if not call:
                continue
            base = call[:-3] if call.endswith("-TV") else call[:-3] if call.endswith("-DT") else call
            rec = {
                "facilityId": int(col("facility_id")),
                "lmsCallSign": call,
                "city": col("community_served_city"),
                "state": col("community_served_state"),
                "rfChannel": col("channel"),
                "virtualChannel": col("tv_virtual_channel") or None,
            }
            # Prefer an exact built-in display call, then -TV.
            prev = found.get(base)
            if prev is None or (prev["lmsCallSign"].endswith("-TV") and not call.endswith("-TV")):
                found[base] = rec
            found[call] = rec
    return found


def lookup_facility(facilities: dict[str, dict], call: str) -> dict | None:
    return facilities.get(call) or facilities.get(call + "-TV") or facilities.get(call + "-DT")


def build_stations(facilities: dict[str, dict]) -> list[dict]:
    stations = []
    for market, _name, _slug in MARKETS:
        for channel, call, network in CURRENT[market]:
            fac = lookup_facility(facilities, call)
            history = NY_HISTORY.get(channel) if market == 501 else HISTORY.get(market, {}).get(channel)
            if history is None:
                source = "fcc-lms" if fac else "project-authored"
                history = [{
                    "callSign": call,
                    "network": network,
                    "startYear": None,
                    "endYear": None,
                    "source": source,
                    "notes": "Current built-in lineup call sign.",
                }]
            station = {
                "stationId": "us-%s-%s" % (market, channel.zfill(3)),
                "marketCode": market,
                "rfChannel": channel,
                "virtualChannel": channel,
                "fccFacilityId": fac["facilityId"] if fac else None,
                "history": history,
            }
            stations.append(station)
    return stations


def write_tsv(path: str, rows: list[tuple[str, int, str]]) -> None:
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write("zip_code\tdma_code\tdma_description\n")
        for zip_code, market, name in rows:
            f.write("%s\t%s\t%s\n" % (zip_code, market, name))


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--census-zcta", help="Local Census ZCTA-county relationship file")
    parser.add_argument("--lms-facility", help="Local FCC LMS facility.dat")
    parser.add_argument("--county-map", default=os.path.join(DATA_DIR, "county-to-market.v1.csv"))
    args = parser.parse_args()

    os.makedirs(DATA_DIR, exist_ok=True)
    os.makedirs(CACHE_DIR, exist_ok=True)

    zcta_path = ensure_census_zcta(args.census_zcta)
    lms_path = ensure_lms_facility(args.lms_facility)
    county_markets = load_county_markets(args.county_map)
    zcta_county = assign_zcta_counties(zcta_path)
    facilities = load_lms_facilities(lms_path)

    zip_rows = []
    zip_json = []
    for zcta, county in sorted(zcta_county.items()):
        market = county_markets.get(county)
        if not market:
            continue
        zip_rows.append((zcta, market[0], market[1]))
        zip_json.append({"zip": zcta, "marketCode": market[0]})

    generated = dt.datetime.now(dt.timezone.utc).replace(microsecond=0).isoformat().replace("+00:00", "Z")
    doc = {
        "schemaVersion": 1,
        "generatedUtc": generated,
        "markets": [
            {"marketCode": code, "name": name, "slug": slug}
            for code, name, slug in MARKETS
        ],
        "stations": build_stations(facilities),
        "zipToMarket": zip_json,
    }

    json_path = os.path.join(DATA_DIR, "station-history.v1.json")
    tsv_path = os.path.join(DATA_DIR, "zip-to-market.v1.tsv")
    with open(json_path, "w", encoding="utf-8") as f:
        json.dump(doc, f, indent=2)
        f.write("\n")
    write_tsv(tsv_path, zip_rows)

    print("Wrote", json_path)
    print("Wrote", tsv_path)
    print("ZIP rows:", len(zip_rows))
    print("Stations:", len(doc["stations"]))
    missing = []
    for station in doc["stations"]:
        current = station["history"][-1]["callSign"]
        if station["fccFacilityId"] is None:
            missing.append(current)
    if missing:
        print("No LMS facility id for:", ", ".join(missing))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
