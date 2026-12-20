#!/usr/bin/env python3
"""Sync We'll Be Right Back break marks into a FieldStation42 database.

Reads an fs42-breaks.json manifest (from GET /RightBack/Export/FieldStation42, or
fetched live with EMBY_URL + EMBY_API_KEY) and writes chapter data into the
FieldStation42 SQLite catalog (runtime/fs42_fluid.db) for matching media paths.

Verified upstream schema (shane-mason/FieldStation42, fs42/fluid_statements.py):

    CREATE TABLE IF NOT EXISTS chapter_points (
        path TEXT REFERENCES file_meta(path) PRIMARY KEY,
        points TEXT,
        last_updated TIMESTAMP
    )

  * path is the file's real path on the FieldStation42 host.
  * points is JSON text: a list of segment objects
        [{"chapter_start": 0.0, "chapter_end": 612.4, "segment_duration": 612.4},
         {"chapter_start": 612.4, "chapter_end": 1300.0, "segment_duration": 687.6}]
    Times are seconds (floats). FieldStation42 treats each chapter_start as a
    content boundary and puts commercials between segments.
  * FieldStation42 only scans a file's embedded chapters when no chapter_points
    row exists for it, so a row written here is kept until the file itself
    changes (a changed file drops its row and is rescanned).

This script turns our break times into those segments. If a matched file has no
chapter_points row yet but is in file_meta, the row is inserted (same as
FieldStation42's own REPLACE INTO chapter_points).

Safety:
  * Defaults to --dry-run: prints what would change, writes nothing.
  * --apply makes a timestamped .bak copy of the database before any write.
  * If the schema differs from the verified one, the script stops with a clear
    message unless you point it at the right columns with the overrides.
  * Media files are never touched.
"""
import argparse
import datetime
import json
import os
import shutil
import sqlite3
import sys
import urllib.request

FS42_TABLE = "chapter_points"
FS42_COLUMNS = {"path", "points", "last_updated"}
PATH_HINTS = ("path", "realpath", "file", "filename", "filepath", "file_path", "media_path")
CHAPTER_HINTS = ("points", "chapter", "chapters", "chapter_marks", "chapter_markers", "chapters_json", "break_points", "breaks")


def log(msg):
    print(msg)


def load_manifest_file(path):
    with open(path, "r", encoding="utf-8") as f:
        return json.load(f)


def fetch_manifest(url, api_key, path_from=None, path_to=None, timeout=60):
    base = url.rstrip("/")
    if not base.endswith("/emby"):
        base += "/emby"
    endpoint = base + "/RightBack/Export/FieldStation42"
    params = []
    if path_from:
        params.append("PathFrom=" + urllib.request.quote(path_from))
        params.append("PathTo=" + urllib.request.quote(path_to or ""))
    if params:
        endpoint += "?" + "&".join(params)
    req = urllib.request.Request(endpoint, headers={"X-Emby-Token": api_key or "", "Accept": "application/json"})
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        return json.loads(resp.read().decode("utf-8"))


def get_field(obj, *names):
    for n in names:
        if n in obj:
            return obj[n]
    lower = {k.lower(): v for k, v in obj.items()}
    for n in names:
        if n.lower() in lower:
            return lower[n.lower()]
    return None


def manifest_entries(manifest):
    entries = get_field(manifest, "entries") or []
    out = []
    for e in entries:
        path = get_field(e, "mediaPath")
        points = get_field(e, "breakPointsSeconds") or []
        if not path:
            continue
        try:
            duration = float(get_field(e, "durationSeconds") or 0)
        except (TypeError, ValueError):
            duration = 0.0
        out.append({
            "itemId": get_field(e, "itemId"),
            "path": path,
            "title": get_field(e, "title"),
            "duration": duration,
            "points": [float(p) for p in points],
        })
    return out


def inspect(conn):
    cur = conn.cursor()
    tables = [r[0] for r in cur.execute(
        "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name")]
    schema = {}
    for t in tables:
        cols = []
        for row in cur.execute('PRAGMA table_info("%s")' % t.replace('"', '""')):
            cols.append({"name": row[1], "type": (row[2] or "").upper(), "pk": row[5]})
        schema[t] = cols
    return schema


def print_schema(schema):
    log("Database tables and columns:")
    for t, cols in schema.items():
        log("  %s" % t)
        for c in cols:
            log("      %-28s %s" % (c["name"], c["type"] or "(no type)"))


def q(name):
    return '"' + name.replace('"', '""') + '"'


def pick_column(cols, hints, override=None):
    names = [c["name"] for c in cols]
    if override:
        for n in names:
            if n.lower() == override.lower():
                return n
        return None
    lowered = {n.lower(): n for n in names}
    for h in hints:
        if h in lowered:
            return lowered[h]
    for h in hints:
        for ln, n in lowered.items():
            if h in ln and "dir" not in ln:
                return n
    return None


def find_target(schema, table=None, path_col=None, chap_col=None):
    candidates = []
    for t, cols in schema.items():
        if table and t.lower() != table.lower():
            continue
        p = pick_column(cols, PATH_HINTS, path_col)
        c = pick_column(cols, CHAPTER_HINTS, chap_col)
        if p and c and p != c:
            candidates.append((t, p, c))
    return candidates


def is_verified_fs42(schema):
    cols = schema.get(FS42_TABLE)
    if not cols:
        return False
    return FS42_COLUMNS.issubset({c["name"].lower() for c in cols})


def norm(path):
    return os.path.normpath(str(path).replace("\\", "/")).replace("\\", "/")


def detect_format(sample, override):
    if override and override != "auto":
        return override
    if sample is None or str(sample).strip() == "":
        return "json"
    s = str(sample).strip()
    if s.startswith("["):
        try:
            arr = json.loads(s)
            if arr and isinstance(arr[0], dict):
                return "fs42-segments" if "chapter_start" in arr[0] else "json-objects"
            if arr and isinstance(arr[0], list):
                return "json-pairs"
        except ValueError:
            pass
        return "json"
    if "," in s and all(_is_float(x) for x in s.split(",") if x.strip()):
        return "csv"
    return None


def _is_float(x):
    try:
        float(x)
        return True
    except ValueError:
        return False


def segments_from_breaks(points, duration):
    """Turn break times into FieldStation42 chapter segments."""
    breaks = sorted({round(float(p), 3) for p in points if 0 < float(p) < duration})
    starts = [0.0] + breaks
    segs = []
    for i, s in enumerate(starts):
        end = starts[i + 1] if i + 1 < len(starts) else round(duration, 3)
        segs.append({
            "chapter_start": s,
            "chapter_end": end,
            "segment_duration": round(end - s, 3),
        })
    return segs


def encode_points(points, fmt, duration):
    pts = sorted(round(float(p), 3) for p in points)
    if fmt == "fs42-segments":
        return json.dumps(segments_from_breaks(pts, duration))
    if fmt == "json":
        return json.dumps(pts)
    if fmt == "json-objects":
        return json.dumps([{"start_time": p} for p in pts])
    if fmt == "json-pairs":
        return json.dumps([[0.0, p] for p in pts])
    if fmt == "csv":
        return ",".join(("%g" % p) for p in pts)
    raise ValueError("unknown chapters format: %s" % fmt)


def fail_schema(conn, schema, msg):
    log("ERROR: " + msg)
    log("Nothing was changed. Check the schema below, then pass --table/--path-column/--chapters-column.")
    print_schema(schema)
    conn.close()
    return 3


def main(argv=None):
    ap = argparse.ArgumentParser(description="Sync We'll Be Right Back break marks into a FieldStation42 database.")
    ap.add_argument("--db", required=True, help="Path to FieldStation42 database, e.g. runtime/fs42_fluid.db")
    ap.add_argument("--manifest", help="Path to fs42-breaks.json (otherwise fetched from EMBY_URL)")
    ap.add_argument("--url", default=os.environ.get("EMBY_URL"), help="Emby base URL (default EMBY_URL)")
    ap.add_argument("--api-key", default=os.environ.get("EMBY_API_KEY"), help="Emby API key (default EMBY_API_KEY)")
    ap.add_argument("--path-from", help="When fetching: Emby path prefix to replace")
    ap.add_argument("--path-to", help="When fetching: replacement prefix on the FieldStation42 host")
    ap.add_argument("--inspect", action="store_true", help="Print tables/columns and exit")
    ap.add_argument("--dry-run", action="store_true", help="Show changes without writing (default)")
    ap.add_argument("--apply", action="store_true", help="Write changes (a timestamped .bak is made first)")
    ap.add_argument("--table", help="Override the target table (default: chapter_points on the verified schema)")
    ap.add_argument("--path-column", help="Override the media path column")
    ap.add_argument("--chapters-column", help="Override the chapters column")
    ap.add_argument("--chapters-format", default="auto",
                    choices=["auto", "fs42-segments", "json", "json-objects", "json-pairs", "csv"],
                    help="How chapter points are stored (default: fs42-segments on the verified schema, else detect)")
    ap.add_argument("--basename", action="store_true", help="Also match by file name when full paths differ")
    ap.add_argument("--no-insert", action="store_true",
                    help="Only update existing chapter_points rows; do not add rows for files FieldStation42 has not scanned yet")
    args = ap.parse_args(argv)

    if args.apply and args.dry_run:
        log("ERROR: choose --dry-run or --apply, not both.")
        return 2
    apply = args.apply

    if not os.path.isfile(args.db):
        log("ERROR: database not found: %s" % args.db)
        return 2

    uri = "file:%s?mode=%s" % (urllib.request.pathname2url(os.path.abspath(args.db)), "rw" if apply else "ro")
    try:
        conn = sqlite3.connect(uri, uri=True)
    except sqlite3.Error as ex:
        log("ERROR: cannot open database: %s" % ex)
        return 2

    schema = inspect(conn)
    overrides = bool(args.table or args.path_column or args.chapters_column)
    verified = is_verified_fs42(schema) and not overrides

    if args.inspect:
        print_schema(schema)
        if is_verified_fs42(schema):
            log("Verified FieldStation42 schema found: chapter_points(path, points, last_updated).")
        else:
            log("Verified FieldStation42 chapter_points table NOT found.")
        conn.close()
        return 0

    if args.manifest:
        try:
            manifest = load_manifest_file(args.manifest)
        except (OSError, ValueError) as ex:
            log("ERROR: cannot read manifest: %s" % ex)
            conn.close()
            return 2
    elif args.url:
        try:
            manifest = fetch_manifest(args.url, args.api_key, args.path_from, args.path_to)
        except Exception as ex:
            log("ERROR: cannot fetch manifest from Emby: %s" % ex)
            conn.close()
            return 2
    else:
        log("ERROR: give --manifest FILE or set EMBY_URL (and EMBY_API_KEY).")
        conn.close()
        return 2

    entries = manifest_entries(manifest)
    log("Manifest entries: %d" % len(entries))

    if verified:
        table, path_col, chap_col = FS42_TABLE, "path", "points"
        log("Schema: verified FieldStation42 chapter_points(path, points, last_updated)")
    else:
        if not overrides and FS42_TABLE in schema:
            return fail_schema(conn, schema, "chapter_points exists but its columns differ from the verified layout.")
        candidates = find_target(schema, args.table, args.path_column, args.chapters_column)
        if not overrides:
            return fail_schema(conn, schema, "the verified FieldStation42 chapter_points table was not found.")
        if len(candidates) != 1:
            return fail_schema(conn, schema, "the override did not identify exactly one target table.")
        table, path_col, chap_col = candidates[0]

    log("Target: table %s, path column %s, chapters column %s" % (table, path_col, chap_col))
    target_cols = {c["name"].lower() for c in schema.get(table, [])}
    has_updated = verified or "last_updated" in target_cols

    cur = conn.cursor()
    rows = cur.execute("SELECT rowid, %s, %s FROM %s" % (q(path_col), q(chap_col), q(table))).fetchall()
    by_path = {}
    by_base = {}
    sample = None
    for rowid, p, ch in rows:
        if p is None:
            continue
        by_path.setdefault(norm(p), []).append((rowid, p))
        by_base.setdefault(os.path.basename(norm(p)), []).append((rowid, p))
        if sample is None and ch not in (None, ""):
            sample = ch

    # Files FieldStation42 knows about (file_meta), for inserting missing chapter rows.
    meta = {}
    meta_dur = {}
    if "file_meta" in schema and {"path", "duration"}.issubset({c["name"].lower() for c in schema["file_meta"]}):
        for p, d in cur.execute("SELECT path, duration FROM file_meta"):
            if p is not None:
                meta.setdefault(norm(p), p)
                meta_dur[norm(p)] = d

    if verified:
        fmt = args.chapters_format if args.chapters_format != "auto" else "fs42-segments"
    else:
        fmt = detect_format(sample, args.chapters_format)
        if fmt is None:
            log("ERROR: cannot tell how chapters are stored (sample value: %r)." % (sample,))
            log("Nothing was changed. Pass --chapters-format fs42-segments|json|json-objects|json-pairs|csv.")
            conn.close()
            return 3
    log("Chapters format: %s" % fmt)

    # action: ("update", rowid, stored_path) or ("insert", None, stored_path)
    changes = []
    unmatched = []
    skipped = []

    # --basename is only allowed when exactly one manifest entry and exactly one DB row share the name.
    manifest_base_count = {}
    for e in entries:
        b = os.path.basename(norm(e["path"]))
        manifest_base_count[b] = manifest_base_count.get(b, 0) + 1
    meta_by_base = {}
    for k in meta:
        meta_by_base.setdefault(os.path.basename(k), []).append(k)

    def basename_unique(key):
        b = os.path.basename(key)
        rows_with = len(by_base.get(b, [])) or len(meta_by_base.get(b, []))
        if manifest_base_count.get(b, 0) != 1 or rows_with != 1:
            log("  WARNING   %s: basename '%s' is ambiguous (%d manifest entr%s, %d DB row%s); skipped"
                % (e["path"], b, manifest_base_count.get(b, 0), "y" if manifest_base_count.get(b, 0) == 1 else "ies",
                   rows_with, "" if rows_with == 1 else "s"))
            return False
        return True

    for e in entries:
        key = norm(e["path"])
        hits = by_path.get(key, [])
        how = "path"
        if not hits and args.basename:
            hits = by_base.get(os.path.basename(key), [])
            how = "basename"
            if hits and not basename_unique(key):
                skipped.append((e["path"], "ambiguous basename"))
                continue
        if not e["points"]:
            skipped.append((e["path"], "no break points in manifest"))
            continue

        duration = e["duration"]
        if hits:
            targets = [("update", rid, p, how) for rid, p in hits]
        elif verified and not args.no_insert and (key in meta or (args.basename and any(
                os.path.basename(k) == os.path.basename(key) for k in meta))):
            if key in meta:
                stored = meta[key]
            else:
                if not basename_unique(key):
                    skipped.append((e["path"], "ambiguous basename"))
                    continue
                stored = [meta[k] for k in meta if os.path.basename(k) == os.path.basename(key)][0]
                how = "basename"
            targets = [("insert", None, stored, how)]
            if duration <= 0:
                duration = float(meta_dur.get(norm(stored)) or 0)
        else:
            unmatched.append(e["path"])
            continue

        if fmt == "fs42-segments":
            if duration <= 0:
                d = meta_dur.get(norm(targets[0][2]))
                duration = float(d or 0)
            if duration <= 0 or max(e["points"]) >= duration:
                if duration <= 0:
                    skipped.append((e["path"], "duration unknown"))
                    continue
        value = encode_points(e["points"], fmt, duration)
        if fmt == "fs42-segments" and len(json.loads(value)) < 2:
            skipped.append((e["path"], "no break point inside the file duration"))
            continue
        for action, rid, stored, h in targets:
            changes.append((action, rid, stored, h, value))

    n_upd = sum(1 for c in changes if c[0] == "update")
    n_ins = sum(1 for c in changes if c[0] == "insert")
    log("Matched: %d update(s), %d insert(s); unmatched: %d; skipped: %d" % (n_upd, n_ins, len(unmatched), len(skipped)))
    for action, rid, stored, how, value in changes:
        verb = ("UPDATE" if action == "update" else "INSERT") if apply else ("WOULD " + ("UPDATE" if action == "update" else "INSERT"))
        log("  %s %s(%s) -> %s" % (verb, "" if rid is None else "rowid=%s " % rid, how, value))
        log("      %s" % stored)
    for path in unmatched:
        log("  NO MATCH  %s" % path)
    for path, why in skipped:
        log("  SKIPPED   %s (%s)" % (path, why))

    if not apply:
        log("Dry run: nothing was written. Re-run with --apply to write.")
        conn.close()
        return 0

    if not changes:
        log("Nothing to write; no backup needed.")
        conn.close()
        return 0

    stamp = datetime.datetime.now().strftime("%Y%m%d-%H%M%S")
    backup = "%s.%s.bak" % (args.db, stamp)
    try:
        try:
            conn.execute("PRAGMA wal_checkpoint(FULL)")
        except sqlite3.Error:
            pass
        # SQLite online backup: a consistent copy even if FieldStation42 writes (or has a WAL) at the same time.
        dst = sqlite3.connect(backup)
        try:
            conn.backup(dst)
        finally:
            dst.close()
        shutil.copystat(args.db, backup)
    except (OSError, sqlite3.Error) as ex:
        log("ERROR: could not create backup %s: %s. Nothing was written." % (backup, ex))
        conn.close()
        return 4
    log("Backup created: %s" % backup)

    now = str(datetime.datetime.now())  # same text form FieldStation42 writes
    try:
        with conn:
            for action, rid, stored, how, value in changes:
                if action == "update":
                    if has_updated:
                        conn.execute("UPDATE %s SET %s = ?, last_updated = ? WHERE rowid = ?" % (q(table), q(chap_col)),
                                     (value, now, rid))
                    else:
                        conn.execute("UPDATE %s SET %s = ? WHERE rowid = ?" % (q(table), q(chap_col)), (value, rid))
                elif has_updated:
                    conn.execute("REPLACE INTO %s (%s, %s, last_updated) VALUES (?, ?, ?)" % (q(table), q(path_col), q(chap_col)),
                                 (stored, value, now))
                else:
                    conn.execute("REPLACE INTO %s (%s, %s) VALUES (?, ?)" % (q(table), q(path_col), q(chap_col)), (stored, value))
    except sqlite3.Error as ex:
        log("ERROR: write failed and was rolled back: %s. Backup: %s" % (ex, backup))
        conn.close()
        return 4
    log("Applied %d update(s) and %d insert(s)." % (n_upd, n_ins))
    conn.close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
