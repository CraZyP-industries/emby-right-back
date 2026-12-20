#!/usr/bin/env python3
"""Remote control for the We'll Be Right Back Emby plugin debug API.

Reads EMBY_URL (e.g. http://emby-host:8096) and EMBY_API_KEY from the
environment, or --url / --api-key. The API key is never printed.
Python 3 standard library only.
"""
import argparse
import json
import os
import sys
import urllib.error
import urllib.parse
import urllib.request

TIMEOUT = 60


class CliError(Exception):
    pass


def base_url(args):
    url = args.url or os.environ.get("EMBY_URL")
    if not url:
        raise CliError("Set EMBY_URL or pass --url (e.g. http://emby-host:8096).")
    url = url.rstrip("/")
    if url.endswith("/emby"):
        url = url[: -len("/emby")]
    return url


def api_key(args):
    key = args.api_key or os.environ.get("EMBY_API_KEY")
    if not key:
        raise CliError("Set EMBY_API_KEY or pass --api-key.")
    return key


def redact(text, key):
    if key and text:
        text = text.replace(key, "***")
        text = text.replace(urllib.parse.quote(key), "***")
    return text


def call(args, method, path, query=None, timeout=TIMEOUT):
    key = api_key(args)
    query = {k: v for k, v in (query or {}).items() if v is not None}
    url = base_url(args) + "/emby" + path
    if query:
        url += "?" + urllib.parse.urlencode(query)
    req = urllib.request.Request(url, method=method)
    req.add_header("X-Emby-Token", key)
    req.add_header("Accept", "application/json")
    if method == "POST":
        req.data = b""
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            body = resp.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        body = e.read().decode("utf-8", "replace") if e.fp else ""
        raise CliError(redact("HTTP %s %s: %s" % (e.code, e.reason, body.strip()), key))
    except urllib.error.URLError as e:
        raise CliError(redact("Could not reach Emby: %s" % (e.reason,), key))
    if not body.strip():
        return None
    try:
        return json.loads(body)
    except ValueError:
        return redact(body, key)


def show(data):
    if isinstance(data, str):
        print(data)
    else:
        print(json.dumps(data, indent=2, sort_keys=False))


def bool_arg(value):
    v = value.strip().lower()
    if v in ("true", "1", "yes", "on"):
        return "true"
    if v in ("false", "0", "no", "off"):
        return "false"
    raise argparse.ArgumentTypeError("expected true or false")


def cmd_livetv_channels(args):
    show(call(args, "GET", "/RightBack/LiveTv/Channels"))


def cmd_livetv_m3u(args):
    show(call(args, "GET", "/RightBack/LiveTv/channels.m3u"))


def cmd_livetv_guide(args):
    show(call(args, "GET", "/RightBack/LiveTv/guide.xmltv"))
def cmd_proxy_sources(args):
    show(call(args, "GET", "/RightBack/LiveTv/Proxy/Sources"))


def cmd_proxy_preview(args):
    show(call(args, "GET", "/RightBack/LiveTv/Proxy/Preview", {"source": args.source}))


def cmd_capabilities(args):
    show(call(args, "GET", "/RightBack/Capabilities"))


def cmd_status(args):
    show(call(args, "GET", "/RightBack/Debug/Status"))


def cmd_logs(args):
    show(call(args, "GET", "/RightBack/Debug/Logs",
              {"lines": args.lines, "category": args.category, "level": args.level}))


def cmd_chapters(args):
    show(call(args, "GET", "/RightBack/Debug/Chapters", {"itemId": args.item_id}))


def cmd_scan(args):
    # ffmpeg reads the whole file, so allow a long wait.
    show(call(args, "POST", "/RightBack/Debug/ScanItem",
              {"itemId": args.item_id, "dryRun": "false" if args.apply else "true",
               # --apply is an intentional write, so it also overrides DryRunPreviewOnly.
               "forceWrite": "true" if (args.apply or args.force_write) else "false"},
              timeout=args.timeout))


def cmd_undo(args):
    show(call(args, "POST", "/RightBack/Debug/Undo", {"itemId": args.item_id}))


def cmd_repair(args):
    show(call(args, "POST", "/RightBack/Debug/Repair", {"itemId": args.item_id}))


def cmd_config(args):
    query = {
        "dryRunPreviewOnly": args.dry_run,
        "enableDebugEndpoints": args.enable_debug,
        "blackMinDurationSeconds": args.black_min,
        "silenceNoiseDb": args.silence_db,
        "minSpacingSeconds": args.min_spacing,
        "maxItemsPerRun": args.max_items,
        "breakLabelPrefix": args.break_prefix,
    }
    if all(v is None for v in query.values()):
        raise CliError("Nothing to change. Pass at least one config option (see config --help).")
    show(call(args, "POST", "/RightBack/Debug/Config", query))


def cmd_filler_audit(args):
    show(call(args, "GET", "/RightBack/Filler/Audit", {
        "profile": args.profile,
        "probeUnprobed": "true" if args.probe_unprobed else None,
        "maxProbe": args.max_probe,
        "limit": args.limit,
    }, timeout=args.timeout))


def cmd_filler_convert(args):
    # Dry run unless --apply. Conversion can take a while, so allow a long wait.
    show(call(args, "POST", "/RightBack/Filler/Convert", {
        "itemId": args.item_id,
        "profile": args.profile,
        "maxItems": args.max,
        "dryRun": "false" if args.apply else "true",
        "quarantine": "true" if args.quarantine else "false",
    }, timeout=args.timeout))


def cmd_filler(args):
    show(call(args, "GET", "/Filler/Clips", {
        "channel": args.channel,
        "type": args.type,
        "decade": args.decade,
        "market": args.market,
        "refresh": "true" if args.refresh else None,
    }))


def cmd_break(args):
    show(call(args, "GET", "/Filler/Break", {
        "seconds": args.seconds,
        "channel": args.channel,
        "decade": args.decade,
        "market": args.market,
        "bumps": "false" if args.no_bumps else None,
    }))


def cmd_lineup(args):
    show(call(args, "GET", "/RightBack/Lineup", {
        "Zip": args.zip,
        "Dma": args.dma,
        "Channels": args.channels,
    }))


def cmd_export_fs42(args):
    show(call(args, "GET", "/RightBack/Export/FieldStation42", {
        "WriteFile": "true" if args.write_file else None,
        "PathFrom": args.path_from,
        "PathTo": args.path_to,
    }))


def cmd_search(args):
    data = call(args, "GET", "/Items", {
        "SearchTerm": args.query,
        "Recursive": "true",
        "IncludeItemTypes": args.types,
        "Limit": args.limit,
        "Fields": "Path,ProductionYear",
    })
    items = (data or {}).get("Items", []) if isinstance(data, dict) else []
    if not items:
        print("No matches.")
        return
    for it in items:
        kind = it.get("Type", "")
        name = it.get("Name", "")
        if kind == "Episode":
            series = it.get("SeriesName") or ""
            season = it.get("ParentIndexNumber")
            ep = it.get("IndexNumber")
            label = "%s S%sE%s %s" % (series, season if season is not None else "?", ep if ep is not None else "?", name)
        else:
            year = it.get("ProductionYear")
            label = "%s%s" % (name, " (%s)" % year if year else "")
        print("%-10s %-8s %s" % (it.get("Id", ""), kind, label.strip()))


def build_parser():
    parser = argparse.ArgumentParser(
        prog="rightback-remote.py",
        description="Remote control for the We'll Be Right Back Emby plugin debug API. "
                    "Uses EMBY_URL and EMBY_API_KEY from the environment unless --url/--api-key are given.")
    parser.add_argument("--url", help="Emby base URL, e.g. http://emby-host:8096 (default: EMBY_URL)")
    parser.add_argument("--api-key", help="Emby admin API key (default: EMBY_API_KEY). Prefer the environment variable.")
    sub = parser.add_subparsers(dest="command", required=True)

    p = sub.add_parser("livetv-channels", help="List virtual Live TV channels and what is on now")
    p.set_defaults(func=cmd_livetv_channels)

    p = sub.add_parser("livetv-m3u", help="Show the virtual Live TV M3U playlist")
    p.set_defaults(func=cmd_livetv_m3u)

    p = sub.add_parser("livetv-guide", help="Show the virtual Live TV XMLTV guide")
    p.set_defaults(func=cmd_livetv_guide)
    p = sub.add_parser("proxy-sources", help="List M3U renumbering proxy sources (admin)")
    p.set_defaults(func=cmd_proxy_sources)
    p = sub.add_parser("proxy-preview", help="Preview M3U proxy renumbering for one source (admin)")
    p.add_argument("--source", required=True, help="Proxy source id")
    p.set_defaults(func=cmd_proxy_preview)
    p = sub.add_parser("capabilities", help="Show plugin capabilities (any logged-in user)")
    p.set_defaults(func=cmd_capabilities)

    p = sub.add_parser("status", help="Show plugin status")
    p.set_defaults(func=cmd_status)

    p = sub.add_parser("logs", help="Show recent debug log entries")
    p.add_argument("--lines", type=int, default=200, help="Number of lines (default 200, max 1000)")
    p.add_argument("--category", help="Filter by category, e.g. scan, ffmpeg, chapters, write, undo, repair")
    p.add_argument("--level", help="Minimum level: debug, info, warn, error")
    p.set_defaults(func=cmd_logs)

    p = sub.add_parser("chapters", help="Show chapters and snapshot info for an item")
    p.add_argument("item_id")
    p.set_defaults(func=cmd_chapters)

    p = sub.add_parser("scan", help="Run break detection on one item (dry run by default)")
    p.add_argument("item_id")
    p.add_argument("--apply", action="store_true", help="Write the break marks (snapshot-first) instead of a dry run; also sends ForceWrite=true so it writes even when DryRunPreviewOnly is on")
    p.add_argument("--force-write", action="store_true", help="Send ForceWrite=true (write even when DryRunPreviewOnly is on; only used together with --apply)")
    p.add_argument("--timeout", type=int, default=3600, help="Seconds to wait for the scan (default 3600)")
    p.set_defaults(func=cmd_scan)

    p = sub.add_parser("undo", help="Restore an item's original chapters")
    p.add_argument("item_id")
    p.set_defaults(func=cmd_undo)

    p = sub.add_parser("repair", help="Re-apply saved break marks")
    p.add_argument("item_id")
    p.set_defaults(func=cmd_repair)

    p = sub.add_parser("config", help="Update allowed test settings")
    p.add_argument("--dry-run", type=bool_arg, help="DryRunPreviewOnly: true or false")
    p.add_argument("--enable-debug", type=bool_arg, help="EnableDebugEndpoints: true or false")
    p.add_argument("--black-min", type=float, help="BlackMinDurationSeconds, e.g. 0.35")
    p.add_argument("--silence-db", type=float, help="SilenceNoiseDb, e.g. -50")
    p.add_argument("--min-spacing", type=float, help="MinSpacingSeconds, e.g. 180")
    p.add_argument("--max-items", type=int, help="MaxItemsPerRun for the overnight scan (0 = no limit)")
    p.add_argument("--break-prefix", help="Break label prefix, e.g. 'WBRB Break'")
    p.set_defaults(func=cmd_config)

    p = sub.add_parser("filler", help="List indexed filler clips")
    p.add_argument("--channel")
    p.add_argument("--type", help="commercial, bump, prebump, postbump, signoff, offair, stationid")
    p.add_argument("--decade", help="e.g. 1980, 1980s, 80s")
    p.add_argument("--market")
    p.add_argument("--refresh", action="store_true", help="Rebuild the index first")
    p.set_defaults(func=cmd_filler)

    p = sub.add_parser("break", help="Build a filled commercial break")
    p.add_argument("--seconds", type=int, help="Wanted break length (default: plugin DefaultBreakSeconds, 180)")
    p.add_argument("--channel")
    p.add_argument("--decade")
    p.add_argument("--market")
    p.add_argument("--no-bumps", action="store_true", help="Do not add pre/post bumps")
    p.set_defaults(func=cmd_break)

    p = sub.add_parser("search", help="Find item IDs by title using Emby's search")
    p.add_argument("query")
    p.add_argument("--types", default="Episode,Movie", help="IncludeItemTypes (default Episode,Movie)")
    p.add_argument("--limit", type=int, default=25)
    p.set_defaults(func=cmd_search)

    p = sub.add_parser("lineup", help="Resolve a local TV channel lineup from a ZIP or DMA")
    p.add_argument("--zip")
    p.add_argument("--dma", help="Manual DMA code (border ZIPs)")
    p.add_argument("--channels", help="Comma-separated reserved channel numbers to avoid")
    p.set_defaults(func=cmd_lineup)

    p = sub.add_parser("export-fs42", help="Export saved break marks for FieldStation42")
    p.add_argument("--write-file", action="store_true", help="Also write <plugin data>/exports/fs42-breaks.json")
    p.add_argument("--path-from", help="Emby path prefix to replace, e.g. /media/")
    p.add_argument("--path-to", help="Replacement prefix, e.g. /mnt/Data/Media/")
    p.set_defaults(func=cmd_export_fs42)
    p = sub.add_parser("filler-audit", help="Audit filler clips for universal MP4 compatibility (admin)")
    p.add_argument("--profile", help="UniversalMp4, Fs42CrtSd, NostalgexHd720, NostalgexHd1080, DirectEmby")
    p.add_argument("--probe-unprobed", action="store_true", help="Run ffprobe on items Emby has not probed")
    p.add_argument("--max-probe", type=int, help="Maximum ffprobe runs when --probe-unprobed is set (default 50)")
    p.add_argument("--limit", type=int, help="Maximum items listed (default 100)")
    p.add_argument("--timeout", type=int, default=600, help="Seconds to wait (default 600)")
    p.set_defaults(func=cmd_filler_audit)

    p = sub.add_parser("filler-convert", help="Convert flagged filler clips to universal MP4 (dry run unless --apply)")
    p.add_argument("--item-id", help="Convert only this filler item")
    p.add_argument("--profile", help="UniversalMp4, Fs42CrtSd, NostalgexHd720, NostalgexHd1080, DirectEmby")
    p.add_argument("--max", type=int, help="Maximum clips to convert or quarantine (default 5)")
    p.add_argument("--apply", action="store_true", help="Actually convert and replace files (default is a dry run)")
    p.add_argument("--quarantine", action="store_true", help="Move corrupt files to the quarantine folder (never deletes them)")
    p.add_argument("--timeout", type=int, default=3600, help="Seconds to wait (default 3600)")
    p.set_defaults(func=cmd_filler_convert)

    return parser


def main(argv=None):
    parser = build_parser()
    args = parser.parse_args(argv)
    try:
        args.func(args)
    except CliError as e:
        print("Error: %s" % e, file=sys.stderr)
        return 1
    except KeyboardInterrupt:
        return 130
    return 0


if __name__ == "__main__":
    sys.exit(main())
