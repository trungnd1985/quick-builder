# Data Model: Crop and Resize Images to Preset Sizes

**Feature**: 070-media-image-presets | **Research**: [research.md](./research.md)

Everything is in the Media module's `media` schema, behind its `DbContext` and site query
filter (Principle V). One migration, `AddImagePresetsAndDerivations`, creates two tables
and changes no existing row.

## 1. Built-in presets (code, not data)

`BuiltInPresets`, in `QuickBuilder.Media/Domain/ImagePresets.cs`. The keys are stable and
never reused.

| Order | Key | English name | Width × height | Default format |
|---|---|---|---|---|
| 1 | `banner` | Banner / hero | 1920 × 600 | original |
| 2 | `social` | Social share | 1200 × 630 | jpeg |
| 3 | `square` | Square | 1080 × 1080 | original |
| 4 | `portrait` | Portrait / story | 1080 × 1920 | original |
| 5 | `card` | Card | 800 × 600 | original |
| 6 | `thumbnail` | Thumbnail | 400 × 400 | original |

- The admin shows `media.presets.builtin.<key>` from its language file.
- The server uses the English names only for the uniqueness check (§2) and in logs. Logs
  carry the key, never a custom name.

## 2. `media.image_preset_lists`: a site's preset list

One row per site that has saved its presets. **No row means the built-in defaults, all
shown, in the order of §1** (FR-019, FR-027).

| Column | Type | Rules |
|---|---|---|
| `site_id` | uuid, PK | site filter |
| `entries` | jsonb, not null | the ordered list below |
| `revision` | bigint, not null | starts at 1 and increases by 1 on each save. It is the concurrency token for FR-022. |
| `updated_at_utc` | timestamptz | |
| `updated_by` | uuid | user id, the same as `uploaded_by` elsewhere |

`entries` is a JSON array, in display order, of:

```jsonc
{ "kind": "builtin", "key": "banner", "hidden": false }
{ "kind": "custom", "id": "6f1c…", "name": "Article header", "width": 1600, "height": 900, "format": "original" }
```

**Domain**: `ImagePresetList`, a small aggregate. `Normalise()` runs on every read and
`Validate()` on every write.
- **Normalise (read)**:
  - append any §1 key that is missing, shown;
  - drop `builtin` entries whose key is not in §1;
  - the result always holds every built-in exactly once.
- **Validate (write)**, failing with `media.preset_invalid` and a `field` and `index` for
  each problem:
  - every §1 key appears exactly once, as `builtin`;
  - a `builtin` entry carries only `key` and `hidden`. Its size, name and format come from
    §1 and cannot be changed (FR-020, FR-021);
  - `custom.id` is a UUID, unique in the list. A new preset may send `null` and gets a
    server-generated v7 id;
  - `custom.name` is trimmed and cleaned of control characters, and is 1–60 characters;
  - names are unique across all entries, compared by the same normaliser as 013 search
    (`SearchText`: case-folded, accents removed), with built-ins using their English names.
    A clash is `media.preset_name_taken` naming the clashing entry;
  - `width` and `height` are whole numbers in 16–8,000, and `width × height` is at most
    `Media:MaxImagePixels`;
  - `format` is one of `original`, `jpeg`, `png` or `webp`;
  - there are at most 50 `custom` entries (`media.preset_limit`).
- **Save**: `expectedRevision` must equal the stored `revision` (0 when there is no row),
  or the save fails with `media.conflict` and the current list is returned. A first save
  inserts the row. A concurrent first insert by another member is caught by the primary
  key and treated as a conflict.

## 3. `media.file_derivations`: what a cropped file was made from

One row per file created by cropping (FR-013).

| Column | Type | Rules |
|---|---|---|
| `file_id` | uuid, PK, FK → `media_files.id` ON DELETE CASCADE | the cropped file |
| `site_id` | uuid, not null | site filter. Equal to the file's site. |
| `attempt_id` | uuid, not null | **unique (`site_id`, `attempt_id`)** (IP-07) |
| `source_file_id` | uuid, null | **no FK**: the original may be purged later (FR-013). Null after an import without the source. |
| `source_content_version` | int, not null | the version that was cropped |
| `source_width`, `source_height` | int, not null | the source's upright size at crop time (IP-12) |
| `preset_key` | text(32), null | a built-in key, or null |
| `preset_id` | uuid, null | a custom preset's id, or null |
| `preset_name` | text(60), null | the preset's name at crop time. Display only. Null for built-ins and when there was no preset. |
| `area_x`, `area_y`, `area_width`, `area_height` | int, not null | upright source pixels (IP-02) |
| `target_width`, `target_height` | int, null | null for free crop |
| `enlarged` | bool, not null | |
| `format` | text(8), not null | `original`, `jpeg`, `png` or `webp`, as requested |
| `created_at_utc` | timestamptz, not null | |

**Lifecycle**:

| Event | Effect on the derivation |
|---|---|
| The crop is saved | inserted in the same transaction as the `media_files` row |
| The cropped file is moved, has its alternative text changed, is trashed or restored | kept |
| The cropped file's **contents are replaced** (013) | **deleted** in the replace transaction (IP-12) |
| The cropped file is purged or deleted | removed by the cascade |
| The original is replaced, trashed, deleted or purged | none. The DTO resolves `source` live, and it is null when the original cannot be shown. |

## 4. `CropRequest` (not stored)

The body of `POST …/files/{fileId}/crops`. See
[contracts/media-api.yaml](./contracts/media-api.yaml).

| Field | Rules |
|---|---|
| `attemptId` | UUID, required |
| `expectedContentVersion` | int, required. Must equal the original's current version, or `media.conflict`. |
| `area` | `{x, y, width, height}`, IP-02 bounds against the current upright `width`/`height` |
| `target` | exactly one of `{preset: key-or-id}`, `{width, height}` or `{free: true}` |
| `enlarge` | bool, default false. Ignored for free crop. |
| `format` | `original`, `jpeg`, `png` or `webp`. When absent: the preset's default, else `original`. |
| `fileName` | optional, cleaned by `MediaFileName.Clean`. The extension is set from the format (IP-06). When absent: the FR-011 suggestion, built on the server too. |
| `altText` | optional, 013 FR-008 rules. When absent: the original's alternative text. |

**Server resolution**, in this order:
1. Find the original, excluding trashed files (404).
2. Check that it can be cropped (`crop_unsupported`).
3. Check the version (409).
4. Resolve the target: an unknown or hidden preset is `media.preset_not_found` (400).
5. Check the area and size (`invalid_crop`, 400).
6. Compute `CropPlan.Resolve` (IP-03).
7. Take a slot and encode (IP-04, IP-08).
8. Store and record (IP-05).

## 5. DTO additions (`MediaFileDto` / admin `MediaFile`)

```ts
canCrop: boolean           // upload capability ∧ JPEG/PNG/WebP/AVIF ∧ !isAnimated ∧ available ∧ metadataState === 'recorded'
derivation: null | {
  source: null | { id: string; fileName: string }   // null when the original is gone or trashed
  sourceContentVersion: number
  sourceWidth: number; sourceHeight: number
  preset: null | { key: string | null; id: string | null; name: string | null }
  area: { x: number; y: number; width: number; height: number }
  target: null | { width: number; height: number }  // null = free crop
  enlarged: boolean
  format: 'original' | 'jpeg' | 'png' | 'webp'
}
```

The crop response is the new file's `MediaFile` with three more fields:
- `enlarged`;
- `reducedFrom` (`{width, height}` or null): the target, when the result is smaller;
- `placedAtTopLevel`: the folder was gone at save time.

## 6. Archive rows (`parts/media`)

- `image-presets.jsonl`: at most one line, `{ "entries": [ … §2 … ] }`. It is written only
  when the site has a row.
- `files.jsonl`: each `MediaFileRow` gains an optional `derivation`, which has the §3
  columns except `file_id`, `site_id` and `attempt_id`, in camelCase. On import a new
  `attempt_id` is generated, `source_file_id` is remapped through `context.Ids`, or null
  when the source is not in the archive, and `preset_id` is kept.

## 7. Migration and upgrade

- `AddImagePresetsAndDerivations` creates both tables and the unique index
  `ix_file_derivations_site_attempt`. It is forward-only and safe to re-run through the EF
  history table.
- No data is backfilled. Existing sites have no list row, so they get the defaults.
  Existing files have no derivation, so they are not crops.
- `UpgradeFrom021Tests` migrates the Media schema back to 021's `AddFileTrash` migration. It asserts that every `media_files` row
  is unchanged and that the preset endpoint returns the six defaults (Principle III).
