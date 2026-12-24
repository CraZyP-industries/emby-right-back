# Filler staging import

Back to the [documentation hub](README.md). Related: [Getting started](GETTING-STARTED.md), [Jellyfin v2.0](JELLYFIN-V2.md).

Phase 1 keeps oversized, silent, and format-non-compliant clips out of break rotation. Dry-run is on by default. Files are moved or copied, never deleted. Convert stays Emby-only.

## Layout

```
Filler/                      # indexed, rotation
  commercials/...
  bumpers/...
  _review/                   # excluded from indexing
    too-long/
    silent/
    noncompliant/
    reels/
  _inbox-accepted/           # human files these after review
_inbox/                      # drop zone beside the library; not indexed
```

The default inbox is a sibling `_inbox` next to the Filler library. If that path would land under `/fieldstation42`, the inbox is placed beside the mount instead.

Accepted clips are **not** auto-filed into `commercials/nbc/1980s/`. They land in `_inbox-accepted/` so a person can file them.

## Settings

| Setting | Default | Meaning |
| --- | --- | --- |
| `MaxClipSeconds` | `120` | Clips longer than this stay out of rotation. A 120-second clip stays eligible. Unknown or non-positive runtime is also excluded and, in staging, goes to `_review` with an unknown-duration reason. On a read-only mount the clip is excluded without being moved. |
| Reel split | `300` | Clips longer than 300 seconds go to `_review/reels`. |
| `SilenceNoiseDb` | `-50` | Same scanner silence threshold. No audio, or mean volume at or below this dB, goes to `_review/silent`. |
| `EnableFillerStagingScan` | `false` | Overnight scan is opt-in. |
| `FillerStagingDryRun` | `true` | Scan and apply write a preview and move nothing. |
| `FillerStagingInboxPath` | blank | Blank uses the sibling `_inbox` default. |
| `FillerStagingSettleSeconds` | `15` | Skip files still being written. |
| `FillerStagingAllowCopyFromReadOnly` | `false` | See the read-only policy below. |
| `FillerStagingReadOnlyRoots` | `/fieldstation42` | Comma-separated roots treated as read-only. Blank clears the list. |

## Read-only mount policy

`FillerStagingAllowCopyFromReadOnly` defaults to **false**.

- **`false` (default):** a read-only `/fieldstation42` mount is strictly report-only. The scan lists clips and writes a preview. Nothing is written, moved, or deleted on the mount. Oversized clips already on the mount stay in place and are left out of the filler index.
- **`true` (opt-in):** copy-only staging. The scanner may copy drop-zone clips from the read-only mount into the writable sibling `_inbox` outside `/fieldstation42`. The source file stays on the mount. The plugin never writes, moves, or deletes any file on the read-only mount. A writable ledger beside the inbox records each imported source path and fingerprint, so a later Apply does not copy the same read-only clip again after it has moved to `_inbox-accepted` or `_review`.

## Detection

First match wins for the `_review` bucket. The report lists every reason.

1. Duration `> 300` → `reels`
2. Duration `> MaxClipSeconds` → `too-long`
3. Silent (`SilenceNoiseDb`) or no audio → `silent`
4. Unknown duration, or auditor `NeedsReencode`, `NeedsRemux`, `Corrupt`, or `Unprobed` → `noncompliant`

Staging runs before convert. Convert and overnight filler checks skip `_review` and `_inbox`. `/Filler/Break` never returns a clip whose path contains `_review`.

## Admin HTTP

All three routes are admin-only.

| Method | Path | Behavior |
| --- | --- | --- |
| GET | `/RightBack/Filler/Staging/Preview` | Last preview report |
| POST | `/RightBack/Filler/Staging/Scan` | Always preview-only. Never moves or copies, even if `DryRun=false` is sent. |
| POST | `/RightBack/Filler/Staging/Apply` | Performs moves and copies only when `DryRun=false`. Default is `DryRun=true`. |

Preview reports are written under `<plugin data>/filler-staging/preview-*.json`. Dry runs never create, write, or delete `.wbrb-write-probe-*` files. Read-only status during a dry run comes from the configured read-only roots and non-mutating OS checks.

Jellyfin can scan and stage. It still does not convert filler. Jellyfin staging takes `StagingLock` and `ScanLock` only. The convert lock applies to Emby only.

## Safety

- Dry-run default. Apply is admin-only. Scan is always preview-only.
- Path traversal, null bytes, symlink leaves, and symlinked parent folders are rejected.
- Destination collisions get a numeric suffix.
- Staging shares a lock with convert on Emby so two movers never touch one file. Jellyfin staging takes `ScanLock` only.
