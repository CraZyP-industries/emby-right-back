#!/usr/bin/env python3
"""Live smoke tests for the We'll Be Right Back (WBRB) Emby plugin.

Runs 10 end-to-end checks against a running Emby server. Pure Python 3 standard library.
The Emby API key is read from the EMBY_API_KEY environment variable and is only ever sent
in the X-Emby-Token header. It is never printed or logged.

Every check is read-only. Two checks open a live stream (HLS and CRT) which takes one WBRB
stream slot for a few seconds each.

Usage:
  EMBY_API_KEY=... scripts/live-emby-smoke.py [--base-url URL] [--channel ID]
                   [--expect-version 1.15.10.0] [--skip-crt] [--json] [--require-selftest]

Exit code: 0 when no check failed (warnings are fine), 1 when any check failed, 2 on bad setup.
"""
import argparse
import json
import os
import re
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import xml.etree.ElementTree as ET

DEFAULT_BASE_URL = "http://192.168.1.244:9096"
PLUGIN_NAME = "We'll Be Right Back"
TIMEOUT = 45
PASS, WARN, FAIL = "pass", "warn", "fail"

CHANNEL_FIELDS = [
    "HasBug",                 # v1.4
    "HasHolidayOverrides",    # v1.5
    "MarathonBlockSize",
    "ClockAlignMinutes",
    "FillerCooldownCount",
    "UnscannedFallbackBreakIntervalMinutes",
    "HlsPath",                # v1.3.1
    "CrtStreamPath",
]
LIVE_STATE_FIELDS = [         # v1.6
    "PlaybackSegmentKind",
    "IsInCommercialBreak",
    "ProgramSecondsRemaining",
    "ProgressPercent",
]

_KEY = os.environ.get("EMBY_API_KEY", "")


class Result:
    def __init__(self, name):
        self.name = name
        self.status = PASS
        self.message = ""
        self.ms = 0
        self.sub = []  # sub-check dicts (SelfTest)
        self.parts = []

    def set(self, status, message):
        order = {PASS: 0, WARN: 1, FAIL: 2}
        if order[status] >= order[self.status]:
            self.status = status
        if message:
            self.parts.append(message)
            self.message = "; ".join(self.parts)
        return self


def scrub(text):
    text = str(text)
    if _KEY:
        text = text.replace(_KEY, "***")
    return text


class Http:
    def __init__(self, base_url):
        self.base = base_url.rstrip("/")

    def url(self, path):
        return self.base + path

    def request(self, path, method="GET", timeout=TIMEOUT, data=None):
        req = urllib.request.Request(self.url(path), method=method, data=data)
        req.add_header("X-Emby-Token", _KEY)
        req.add_header("Accept", "*/*")
        if method == "POST":
            req.add_header("Content-Type", "application/json")
        try:
            return urllib.request.urlopen(req, timeout=timeout)
        except urllib.error.HTTPError as e:
            return e

    def get(self, path, timeout=TIMEOUT, method="GET", data=None):
        resp = self.request(path, method=method, timeout=timeout, data=data)
        try:
            body = resp.read()
        finally:
            resp.close()
        return resp.getcode(), dict(resp.headers.items()), body

    def get_json(self, path, timeout=TIMEOUT, method="GET"):
        status, headers, body = self.get(path, timeout=timeout, method=method, data=b"{}" if method == "POST" else None)
        parsed = None
        if body:
            try:
                parsed = json.loads(body.decode("utf-8-sig"))
            except ValueError:
                parsed = None
        return status, parsed, body


def ci_get(obj, key, default=None):
    """Case-insensitive dict lookup (Emby returns PascalCase, the exporter camelCase)."""
    if isinstance(obj, dict):
        for k, v in obj.items():
            if k.lower() == key.lower():
                return v
    return default


def find_key(obj, key):
    """True when key exists anywhere in a nested JSON value (case-insensitive)."""
    if isinstance(obj, dict):
        for k, v in obj.items():
            if k.lower() == key.lower() or find_key(v, key):
                return True
    elif isinstance(obj, list):
        return any(find_key(v, key) for v in obj)
    return False


def need_ok(status, what):
    if status != 200:
        raise CheckFail("%s returned HTTP %s" % (what, status))


class CheckFail(Exception):
    pass


# ---------------------------------------------------------------- checks

def check_plugins(http, args, r, ctx):
    status, plugins, _ = http.get_json("/emby/Plugins")
    need_ok(status, "/emby/Plugins")
    plugin = None
    for p in plugins or []:
        if ci_get(p, "Name") == PLUGIN_NAME:
            plugin = p
            break
    if not plugin:
        raise CheckFail("%s is not loaded" % PLUGIN_NAME)
    version = ci_get(plugin, "Version")
    ctx["version"] = version
    r.set(PASS, "%s %s loaded" % (PLUGIN_NAME, version))
    if args.expect_version and str(version) != args.expect_version:
        raise CheckFail("version is %s, expected %s" % (version, args.expect_version))


def check_hwaccel(http, args, r, ctx):
    status, data, _ = http.get_json("/emby/RightBack/LiveTv/HardwareAccel")
    need_ok(status, "HardwareAccel")
    effective = ci_get(data, "EffectiveMode")
    if not effective:
        raise CheckFail("no EffectiveMode in response")
    r.set(PASS, "%s -> %s%s" % (ci_get(data, "ConfiguredMode"), effective,
                                " (fell back)" if ci_get(data, "FellBackToSoftware") else ""))


def check_channels(http, args, r, ctx):
    status, data, _ = http.get_json("/emby/RightBack/LiveTv/Channels")
    need_ok(status, "Channels")
    channels = ci_get(data, "Channels") or []
    if len(channels) < 1:
        raise CheckFail("no channels returned (Enabled=%s)" % ci_get(data, "Enabled"))
    ctx["channels"] = channels
    missing = [f for f in CHANNEL_FIELDS if not all(find_key(c, f) for c in channels)]
    r.set(PASS, "%d channels" % len(channels))
    if missing:
        r.set(WARN, "missing v1.4-v1.6 fields: " + ", ".join(missing))
    ids = [ci_get(c, "Id") for c in channels]
    if args.channel not in ids:
        r.set(WARN, "channel '%s' not found (have %s...)" % (args.channel, ", ".join(str(i) for i in ids[:5])))


def check_holidays(http, args, r, ctx):
    status, data, _ = http.get_json("/emby/RightBack/LiveTv/Holidays")
    need_ok(status, "Holidays")
    tz = ci_get(data, "TimeZoneId")
    presets = ci_get(data, "Presets") or []
    if not tz:
        raise CheckFail("no TimeZoneId")
    if not presets:
        raise CheckFail("no holiday presets")
    r.set(PASS, "%s, %d presets" % (tz, len(presets)))


def check_client(http, args, r, ctx):
    status, lineup, _ = http.get_json("/emby/RightBack/Client/Lineup")
    need_ok(status, "Client/Lineup")
    lch = ci_get(lineup, "Channels") or []
    status, top, _ = http.get_json("/emby/RightBack/Client/TopShelf")
    need_ok(status, "Client/TopShelf")
    items = ci_get(top, "Items") or []
    if not lch:
        raise CheckFail("Client/Lineup has no channels")
    r.set(PASS, "lineup %d channels, top shelf %d items" % (len(lch), len(items)))
    if not items:
        r.set(WARN, "TopShelf is empty, live-state fields not checked")
        return
    missing = [f for f in LIVE_STATE_FIELDS if not any(find_key(i, f) for i in items)]
    if missing:
        raise CheckFail("TopShelf missing live-state fields: " + ", ".join(missing))


def check_fs42(http, args, r, ctx):
    status, data, _ = http.get_json("/emby/RightBack/LiveTv/FieldStation42/Export")
    need_ok(status, "FieldStation42/Export")
    count = ci_get(data, "stationCount")
    warnings = ci_get(data, "warnings") or []
    if count is None:
        raise CheckFail("no stationCount")
    if warnings:
        raise CheckFail("%d export warning(s): %s" % (len(warnings), "; ".join(str(w) for w in warnings[:3])))
    r.set(PASS, "%s stations, 0 warnings" % count)


def check_m3u_xmltv(http, args, r, ctx):
    status, _, body = http.get("/emby/RightBack/LiveTv/channels.m3u")
    need_ok(status, "channels.m3u")
    text = body.decode("utf-8", "replace")
    if not text.startswith("#EXTM3U"):
        raise CheckFail("playlist does not start with #EXTM3U")
    numbers = re.findall(r'tvg-chno="([^"]*)"', text)
    dups = sorted({n for n in numbers if numbers.count(n) > 1})
    if dups:
        raise CheckFail("duplicate channel numbers: " + ", ".join(dups))
    status, _, body = http.get("/emby/RightBack/LiveTv/guide.xml")
    need_ok(status, "guide.xml")
    try:
        root = ET.fromstring(body)
    except ET.ParseError as e:
        raise CheckFail("guide.xml does not parse: %s" % e)
    if root.tag != "tv":
        raise CheckFail("guide.xml root is <%s>, expected <tv>" % root.tag)
    chans = len(root.findall("channel"))
    progs = len(root.findall("programme"))
    if chans < 1 or progs < 1:
        raise CheckFail("guide.xml has %d channels and %d programmes" % (chans, progs))
    r.set(PASS, "m3u %d channels (unique numbers), xmltv %d channels / %d programmes" % (len(numbers), chans, progs))


def check_hls(http, args, r, ctx):
    path = "/emby/RightBack/LiveTv/hls/%s/live.m3u8" % urllib.parse.quote(args.channel)
    status, _, body = http.get(path)
    need_ok(status, "live.m3u8")
    text = body.decode("utf-8", "replace")
    if not text.startswith("#EXTM3U"):
        raise CheckFail("playlist does not start with #EXTM3U")
    lines = [l.strip() for l in text.splitlines()]
    segs = [l for l in lines if l and not l.startswith("#")]
    if len(segs) < 3:
        raise CheckFail("only %d segment(s), need 3" % len(segs))
    stamps = [l.split(":", 1)[1] for l in lines if l.startswith("#EXT-X-PROGRAM-DATE-TIME:")]
    if not stamps:
        raise CheckFail("no #EXT-X-PROGRAM-DATE-TIME tags")
    if not all(re.search(r"(Z|[+-]00:?00)$", s) for s in stamps):
        raise CheckFail("PROGRAM-DATE-TIME is not UTC: " + stamps[0])
    seg_url = urllib.parse.urljoin(http.url(path), segs[0])
    # Same server only. Never send the token anywhere else.
    if urllib.parse.urlsplit(seg_url).netloc != urllib.parse.urlsplit(http.base).netloc:
        raise CheckFail("segment URL points at another host")
    status, _, ts = http.get(seg_url[len(http.base):])
    need_ok(status, "first segment")
    if len(ts) < 189 or ts[0] != 0x47 or ts[188] != 0x47:
        raise CheckFail("first segment is not MPEG-TS (sync byte 0x47 missing at offset 0 / 188)")
    r.set(PASS, "%d segments, UTC timestamps, first .ts %d bytes, sync 0x47 at 0 and 188" % (len(segs), len(ts)))


def check_crt(http, args, r, ctx):
    path = "/emby/RightBack/LiveTv/stream/%s?profile=crt" % urllib.parse.quote(args.channel)
    resp = http.request(path, timeout=TIMEOUT)
    try:
        if resp.getcode() != 200:
            raise CheckFail("CRT stream returned HTTP %s" % resp.getcode())
        data = b""
        deadline = time.time() + TIMEOUT
        while len(data) < 65536 and time.time() < deadline:
            chunk = resp.read(65536 - len(data))
            if not chunk:
                break
            data += chunk
    finally:
        resp.close()
    if len(data) < 65536:
        raise CheckFail("only %d bytes before the stream ended" % len(data))
    bad = [i for i in range(0, 65536 - 188 + 1, 188) if data[i] != 0x47]
    if bad:
        raise CheckFail("MPEG-TS sync byte 0x47 missing at offset %d" % bad[0])
    r.set(PASS, "64 KB of MPEG-TS, sync bytes OK (%d packets)" % (65536 // 188))


def check_selftest(http, args, r, ctx):
    status, data, body = http.get_json("/emby/RightBack/Diagnostics/SelfTest", method="POST", timeout=TIMEOUT)
    if status in (403, 404) and not args.require_selftest:
        # 403 = EnableDebugEndpoints is off. 404 = plugin older than 1.6.1.
        r.set(WARN, "SelfTest unavailable (HTTP %s). Turn on EnableDebugEndpoints in plugin settings." % status if status == 403
              else "SelfTest endpoint not found (HTTP 404). Plugin older than 1.6.1?")
        return
    need_ok(status, "Diagnostics/SelfTest")
    checks = ci_get(data, "checks") or []
    r.sub = checks
    p, w, f = (ci_get(data, "passedCount"), ci_get(data, "warningCount"), ci_get(data, "failedCount"))
    msg = "plugin %s: %s pass, %s warn, %s fail in %s ms" % (ci_get(data, "pluginVersion"), p, w, f, ci_get(data, "durationMs"))
    if not ci_get(data, "overallPass"):
        raise CheckFail(msg)
    r.set(WARN if w else PASS, msg)


CHECKS = [
    ("Plugins", check_plugins),
    ("HardwareAccel", check_hwaccel),
    ("Channels", check_channels),
    ("Holidays", check_holidays),
    ("ClientLineupAndTopShelf", check_client),
    ("FieldStation42Export", check_fs42),
    ("M3uAndXmltv", check_m3u_xmltv),
    ("LiveHlsTune", check_hls),
    ("LiveCrtStream", check_crt),
    ("ServerSelfTest", check_selftest),
]


def run(args):
    http = Http(args.base_url)
    ctx = {}
    results = []
    for name, fn in CHECKS:
        r = Result(name)
        if name == "LiveCrtStream" and args.skip_crt:
            r.set(WARN, "skipped (--skip-crt)")
            r.ms = 0
            results.append(r)
            continue
        start = time.time()
        try:
            fn(http, args, r, ctx)
        except CheckFail as e:
            r.set(FAIL, scrub(e))
        except urllib.error.URLError as e:
            r.set(FAIL, "connection error: " + scrub(getattr(e, "reason", e)))
        except Exception as e:  # timeouts, bad JSON, anything unexpected
            r.set(FAIL, "%s: %s" % (type(e).__name__, scrub(e)))
        r.ms = int((time.time() - start) * 1000)
        if r.status == PASS and not r.message:
            r.message = "ok"
        results.append(r)
    return results


def print_table(results, args):
    marks = {PASS: "PASS", WARN: "WARN", FAIL: "FAIL"}
    print("WBRB live smoke test -> %s (channel %s)" % (args.base_url, args.channel))
    print("%-4s  %-25s %7s  %s" % ("", "Check", "ms", "Result"))
    print("-" * 100)
    for r in results:
        print("%-4s  %-25s %7d  %s" % (marks[r.status], r.name, r.ms, r.message))
        for c in r.sub:
            print("        %-4s %-31s %5sms  %s" % (marks.get(str(ci_get(c, "status")), "?"), ci_get(c, "name"),
                                                   ci_get(c, "durationMs"), scrub(ci_get(c, "message"))))
    print("-" * 100)
    counts = {s: sum(1 for r in results if r.status == s) for s in (PASS, WARN, FAIL)}
    print("%d passed, %d warnings, %d failed" % (counts[PASS], counts[WARN], counts[FAIL]))


def main(argv=None):
    ap = argparse.ArgumentParser(description="Live smoke tests for the We'll Be Right Back Emby plugin.")
    ap.add_argument("--base-url", default=DEFAULT_BASE_URL, help="Emby server URL (default %(default)s)")
    ap.add_argument("--channel", default="nickelodeon", help="channel id to tune (default %(default)s)")
    ap.add_argument("--expect-version", help="fail unless the plugin reports exactly this version, e.g. 1.7.0.0")
    ap.add_argument("--skip-crt", action="store_true", help="skip the CRT stream check")
    ap.add_argument("--json", action="store_true", help="print JSON instead of a table")
    ap.add_argument("--require-selftest", action="store_true", help="fail (not warn) when the server SelfTest endpoint is disabled")
    args = ap.parse_args(argv)
    if not _KEY:
        print("EMBY_API_KEY is not set.", file=sys.stderr)
        return 2
    args.base_url = args.base_url.rstrip("/")
    results = run(args)
    failed = sum(1 for r in results if r.status == FAIL)
    if args.json:
        print(json.dumps({
            "baseUrl": args.base_url,
            "channel": args.channel,
            "passed": sum(1 for r in results if r.status == PASS),
            "warnings": sum(1 for r in results if r.status == WARN),
            "failed": failed,
            "overallPass": failed == 0,
            "checks": [{"name": r.name, "status": r.status, "durationMs": r.ms, "message": r.message, "subChecks": r.sub}
                       for r in results],
        }, indent=2))
    else:
        print_table(results, args)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
