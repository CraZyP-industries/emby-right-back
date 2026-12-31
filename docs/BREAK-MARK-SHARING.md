# Break sharing between Emby and Jellyfin

Back to the [documentation hub](README.md).

We'll Be Right Back stores `WBRB Break` chapters in each server's own database. A library scanned on Emby is not scanned again on Jellyfin when break sharing is turned on and both servers can read the same media files.

Sharing is **off** by default. Blank folder settings keep it inactive. Preview never writes. Media files are never written. Import writes chapters only, under the same scan lock and safety rules as a break scan. Keep **Commercial skip = None**. Commercial breaks are never skippable.

## Settings

| Setting | Default | Meaning |
| --- | --- | --- |
| `EnableBreakMarkSharing` | `false` | Turns the admin preview, export, and import routes on |
| `BreakMarkShareDirectory` | blank | Folder both servers can read and write. Blank keeps sharing inactive |
| `BreakMarkLibraryRoot` | blank | Folder that contains the shared media. Relative paths are computed from this root. Blank keeps sharing inactive |
| `DryRunPreviewOnly` | `true` | Import stays a dry run unless this is off, or the caller sends `ForceWrite=true` with `DryRun=false` |

Each server sets `BreakMarkLibraryRoot` to the path where **that** server sees the library. The relative path under that root must be the same on both servers. The share folder is separate from the media folders and from each plugin's snapshot folder.

## What a sidecar stores

One JSON file per media file, named from a hash of the relative path:

- relative path under the library root
- file size
- content hash (the whole file when it is at most 2 MiB, otherwise the first and last 1 MiB plus the length)
- duration
- provider ids, when the server has them
- the saved `WBRB Break` marks

A sidecar is trusted only when the relative path, size, and content hash still match, the duration is within 2 seconds, and any provider id present on both sides agrees. A replaced or edited file is rejected. Marks are not applied from the path alone.

## Setup

1. Scan the library on one server and confirm the `WBRB Break` chapters.
2. On both servers, set the same share folder and each server's library root. Leave `EnableBreakMarkSharing` off until those paths are saved.
3. Turn `EnableBreakMarkSharing` on.
4. Call `GET /RightBack/BreakShare/Preview` (admin). Read the export and import rows. Nothing is written.
5. On the server that already has the marks, `POST /RightBack/BreakShare/Export` with `DryRun=true`, then again with `DryRun=false` to write the sidecar files.
6. On the other server, preview again. Import with `POST /RightBack/BreakShare/Import`. The default is a dry run. While `DryRunPreviewOnly` is on, `DryRun=false` stays a dry run unless `ForceWrite=true` is also sent.
7. Items that already have saved break marks, items whose breaks were undone, and items tagged `wbrb-original-filler` are skipped. A sidecar whose file changed is rejected.

`GET /RightBack/Capabilities` reports `Features.BreakMarkSharing` and the three route paths. The routes are admin-only.

## What sharing does not do

- It does not copy chapters through the media files.
- It does not scan with ffmpeg.
- It does not overwrite an item that already has `WBRB Break` chapters.
- It does not run unless an admin calls export or import. There is no overnight share task.
