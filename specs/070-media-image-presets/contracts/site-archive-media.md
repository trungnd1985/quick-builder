# Contract change: `media` archive part (site-archive.md §4)

**Feature**: 070 | **Research**: IP-15 | **Change**: additive. The media part stays at version 1,
and the archive `format` does not change.

These lines are added to [docs/contracts/site-archive.md](../../../docs/contracts/site-archive.md)
in the same PR.

## New entry: `parts/media/image-presets.jsonl`

- It is optional. It is written only when the site has saved its preset list, and it holds
  exactly one line:

  ```json
  {"entries":[{"kind":"builtin","key":"banner","hidden":false},{"kind":"custom","id":"0193…","name":"Article header","width":1600,"height":900,"format":"original"},{"kind":"builtin","key":"portrait","hidden":true}]}
  ```

- `entries` follows the rules of data-model.md §2, and the built-ins may appear in any
  order.
- **When the entry is absent**, the imported site uses the built-in defaults. Every
  archive made before 070 is such an archive.
- **On import**, the list is validated as a save would be. A failure is reported by the
  check as `transfer.document_invalid` for `media`, and nothing is imported. Custom preset ids
  are kept.

## New optional field on `parts/media/files.jsonl` rows: `derivation`

```json
"derivation": {
  "sourceFileId": "1cbdfc7f-…", "sourceContentVersion": 2,
  "sourceWidth": 4000, "sourceHeight": 3000,
  "presetKey": "banner", "presetId": null, "presetName": null,
  "area": { "x": 0, "y": 900, "width": 4000, "height": 1250 },
  "target": { "width": 1920, "height": 600 },
  "enlarged": false, "format": "original", "createdAtUtc": "2026-11-29T10:00:00Z"
}
```

- It is absent, or `null`, for a file that is not a crop.
- **On import**:
  - `sourceFileId` is remapped like any file id, or set to `null` when that file is not
    in the archive;
  - a new attempt id is generated.
- A release from before 070 ignores the field, because archive JSON allows unknown
  members. The file then imports as an ordinary file.

## Merge

A merge keeps the target site's own preset list, and takes the archive's only when the target
has never saved one. A new site and a restore take the archive's list; a restore of an archive
without one goes back to the defaults.

## Tests

- `tests/QuickBuilder.IntegrationTests/Media/MediaTransferPresetTests.cs` covers the round trip
  (two custom presets, one hidden built-in and a crop), a crop exported without its original, and
  a site that never saved presets.
- The existing `0.2.qbsite` golden archive must keep importing with defaults
  (`ArchiveFromPreviousReleaseTests`). No new fixture archive is added: that folder holds one
  archive per release of the seeded demo site, and every one of them is imported and rendered.
