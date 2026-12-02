# Research: Crop and Resize Images to Preset Sizes

**Feature**: 070-media-image-presets | **Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

Each decision gives what was chosen, why, and what else was considered. IDs are `IP-nn`.
Earlier decisions this builds on are cited by their own IDs (003 `M-nn`, 013 `MV-nn`,
020 `ST-nn`, 021 `TR-nn`).

## IP-01 Where cropping runs: on the server, from the original

**Decision**: The admin sends only numbers: the crop area in the original's upright pixels,
the target, the format and the name. The server decodes the stored original, crops, resizes
and encodes. The browser never uploads pixels.

**Rationale**:
- FR-006 wants the result made from the full original. The dialog shows a preview-sized
  variant (IP-10), so a browser-side crop would either upscale a variant or download a
  20 MiB original first.
- It reuses the hardened libvips runtime (013 MV-09: allow-listed loaders, no operation
  cache, one thread per operation) and its colour handling (sRGB conversion, IP-04).
- The upload checks then apply to the result exactly, because the result goes through the
  same pipeline (IP-05).
- A crafted request can only name an area of a file the member may already see.

**Alternatives considered**:
- *Canvas crop in the browser, then a normal upload.* Rejected. It is lossy (the browser
  re-encodes), loses colour profiles, handles orientation differently in each browser, and
  cannot make AVIF.
- *A client-side WebAssembly libvips.* Rejected. It adds a large dependency (Principle XI)
  for no gain over the server pipeline the product already ships.

## IP-02 The crop recipe and its coordinate space

**Decision**: A crop is `{ area: {x, y, width, height}, target, enlarge, format }`.
- `area` is in the **upright** pixel space of the original's current content version,
  that is, after EXIF orientation: the space of the recorded `width` × `height` (013
  `MediaFile.Width/Height` are already "displayed" dimensions).
- `target` is `{ "preset": "<key>" }`, `{ "width": W, "height": H }`, or `{ "free": true }`.
  For a preset, the server resolves the key against the site's list at save time and
  records the resolved size (FR-013a: a preset changed later is not re-applied).
- The server validates:
  - `0 ≤ x`, `0 ≤ y`, `1 ≤ width`, `1 ≤ height`, `x + width ≤ W₀` and `y + height ≤ H₀`;
  - for a fixed target, the area's ratio must match the target's within the rounding of
    one source pixel on each edge (|w·H − h·W| ≤ max(W, H));
  - target sides in 16–8,000 (FR-008), and the result within `Media:MaxImagePixels`.

**Rationale**: Upright space is what the member sees and what the stored dimensions
already mean, so the admin needs no orientation logic. The ratio tolerance accepts the
integer rounding a pointer drag produces, without letting a free shape pass as a preset.

**Alternatives considered**:
- *Fractions of the image (0–1).* Rejected. They are imprecise at 1-pixel steps (FR-028)
  and harder to test against SC-003's "within 1 source pixel".
- *Stored (pre-orientation) coordinates.* Rejected. They would push EXIF maths into the
  admin.

## IP-03 Result size, the no-enlargement rule, and rounding

**Decision**, computed by one pure function `CropPlan.Resolve`, mirrored in the admin's
`cropGeometry.ts` and checked by shared test vectors (IP-13):
- **Free crop**: result = area size, with no resampling at all.
- **Fixed target `W × H`, area `w × h`**:
  - if `w ≥ W` (so `h ≥ H` within tolerance), or `enlarge` is set: the result is `W × H`;
  - otherwise, by default, the result is `w × round(w·H/W)`: the largest size of the
    target's shape that the area holds, at least 16 pixels on each side.
  - The response and the dialog both report `enlarged: true|false` and
    `reducedFrom: {width, height}` when the result is smaller than the target.

**Rationale**: FR-007 as clarified. Rounding the height from the width keeps the shape
within half a pixel, and the floor of 16 matches FR-008.

## IP-04 The imaging pipeline for a crop

**Decision**: a new `ICropEncoder` / `CropEncoder` next to `VariantEncoder`, built on
NetVips 3.2.0 (already shipped, MIT, 013 MV-09). In order:
1. **Load.** Use `Image.NewFromBuffer` with `access: Sequential` when the EXIF orientation
   is 1 or 2, and `Random` otherwise, because a flip or turn needs random access. For JPEG, when
   the result is at most half the area on both sides, pass `shrink` 2, 4 or 8 and scale
   the area by the same factor, so a 24 MP photo decodes at a quarter of the work.
2. **Upright.** Call `Autorot()`, so the image is in the upright space of IP-02.
3. **Crop.** Call `ExtractArea(x, y, w, h)`.
4. **Resize.** When the size changes, call `Resize(W/w, vscale: H/h, kernel: Lanczos3)`.
   It runs in linear light only for 16-bit input, and uses libvips defaults otherwise, as
   variants do.
5. **Colour.** When an ICC profile is embedded, `IccTransform("srgb")` to sRGB. This
   matches the variants' `outputProfile: "srgb"` and is what "keep the colour profile so
   colours look the same" means once the profile itself is dropped (013 FR-023, clarified
   FR-006).
6. **Output format** (IP-06).
   - JPEG from an image with alpha is flattened onto white, `Flatten(background: [255,255,255])`.
   - PNG and WebP keep alpha.
7. **Save** with `keep: None`: no EXIF, GPS, XMP or ICC data. The per-format quality is
   the same as for variants. Those settings move into one shared
   `ImageSaveSettings.Save(image, format)` used by both encoders, so the two cannot drift.

Animated images, GIF, documents, `metadataState` other than `recorded`, and unavailable
bytes are refused before decoding (FR-001) with `media.crop_unsupported`. A trashed or
deleted file is `media.not_found`. Bytes found missing when the original is opened (the
file looked available, but the storage read returns nothing) are also
`media.crop_unsupported`, because `canCrop` is false for unavailable files.

**Rationale**: It reuses the same runtime and the same save settings. Shrink-on-load
covers the common case (a large photo to a smaller preset) within SC-002's 5 seconds on 2
vCPUs. The 013 golden-size tests already show similar timings for 24 MP thumbnails.

**Alternatives considered**:
- *`Image.Thumbnail` with `crop`.* Rejected. It can only centre or take the "interesting"
  area, not an arbitrary rectangle.
- *Always loading with random access.* Rejected. It decodes the whole image into memory
  for no benefit on orientations 1–4.

## IP-05 Storing the result: through the upload pipeline

**Decision**: The encoded bytes are passed to the existing
`UploadPipeline.StoreAsync(key, fileName, declaredType, new MemoryStream(bytes))`, and the
row is recorded as `UploadFileHandler` does. That step is extracted into a shared
`LibraryWriter.AddAsync`, so upload and crop share the record, the orphan clean-up, the
log line and `ThumbnailQueue.Enqueue`.

**Rationale**:
- "Same checks as upload" holds by construction: type sniffing, the size limit, the pixel
  limit, the metadata probe, storage full or unavailable, and the folder check.
- The result gets dimensions, `metadataState`, a thumbnail and on-demand 013 variants like
  any upload (FR-010).
- The site-write gate covers the save, so an import in progress is refused with 423
  `site.import_in_progress` (020 ST-07) and nothing new is needed.

**Folder**: the folder is read from the original **at save time**. If that folder was
deleted while the bytes were being stored, the foreign-key violation that today returns
`media.folder_not_found` is instead retried once at the top level for crops, and the
response carries `placedAtTopLevel: true` (spec edge case).

**Alternatives considered**: *A separate store path for derived files.* Rejected: it would
duplicate every upload check.

## IP-06 Output format

**Decision**: `format` is `original | jpeg | png | webp`.
- `original` is the default unless the preset names another. It keeps AVIF for an AVIF
  original. If `ImagingRuntime.AvifVariants` is false, the bundled libvips can neither read
  nor write AVIF. AVIF files then cannot be cropped at all: `canCrop` is false, and a
  request is `media.crop_unsupported` whatever the format.
- Built-in **Social share** defaults to `jpeg` (clarification).
- The file extension follows the format (FR-011). The server re-derives the extension from
  the format and replaces whatever extension the submitted name carries, so the type
  check in `UploadPipeline` always agrees.

**Rationale**: As clarified. AVIF is not a conversion target (spec Assumptions).

## IP-07 Retrying safely: the attempt id

**Decision**:
- The dialog makes a random `attemptId` (UUID) when it opens and reuses it for every retry
  of the same save. It makes a new one after a successful save, or when any input changes.
- The derivation row has a unique index on `(site_id, attempt_id)`.
- The handler first looks the attempt up. If it is found, it returns `200` with the
  existing file, without decoding anything.
- Two concurrent requests with the same attempt can both encode. The loser's insert hits
  the unique index, so its stored bytes are removed (as `UploadFileHandler` does on any
  failed insert) and it returns the winner's file with `200`.
- File ids stay server-generated v4 (003: the id is the public address).

**Rationale**: FR-015 with nothing new: no idempotency middleware and no cache. The codebase
has no idempotency-key mechanism, and one table index is the smallest thing that works
across instances.

**Alternatives considered**:
- *A client-chosen file id.* Rejected. It breaks the CSPRNG-id rule.
- *An `Idempotency-Key` header with a response cache.* Rejected. It needs a general
  mechanism (Principle XI).

## IP-08 Concurrency and time limits shared with variants

**Decision**:
- The variant service's semaphore is extracted into a singleton `ImagingSlots` (size
  `Media:Variants:MaxConcurrent`). Variants and crops both take a slot, which meets FR-016's
  "same limits".
- A crop waits for a slot, then encodes, all within `Media:Variants:Timeout` (default 10
  seconds), as variants do.
  - Running out of time while **waiting** returns `503 media.busy` with `Retry-After: 2`.
    The dialog keeps the crop and offers to retry with the same attempt.
  - Running out of time while **encoding** returns `400 media.crop_failed`, and nothing is
    stored.
- Writing the bytes then takes the upload gate (003 M-23), as an upload does.
- **No new configuration keys.** The operator documentation says that the two variant
  keys also govern crops.

**Rationale**: SC-005 and 013 FR-029. A crop of a large image is the same kind of CPU and
memory load as a variant, and one shared bound keeps the 2 vCPU reference responsive. 10
seconds is twice the SC-002 target.

**Alternatives considered**: *`Media:Crops:MaxConcurrent` and `Media:Crops:Timeout`.*
Rejected for now (Principle XI). Separate keys can be added if operators need to tune
crops apart from variants.

## IP-09 Where presets live and how they are stored

**Decision**:
- Presets belong to the **Media** module. A table `media.image_preset_lists` holds one row
  per site that has ever changed its presets: `site_id` (PK), `entries jsonb`,
  `revision bigint` and `updated_at_utc`/`updated_by`.
- **No row** means the built-in defaults. So upgrading writes no data, and every existing
  and new site has the defaults (FR-019, FR-027).
- `entries` is the whole ordered list (data-model.md §2). Built-ins appear as
  `{ kind: "builtin", key, hidden }`. Custom presets are
  `{ kind: "custom", id, name, width, height, format }`.
  - A built-in key missing from a stored list (one added by a later release) is appended,
    shown, at read time.
  - An unknown built-in key (one removed by a later release) is dropped at read time.
- A save replaces the list as one unit, guarded by `revision`. A stale revision gets `409
  media.conflict` with the current list in the body (FR-022), which is the same pattern
  as the folder tree's revision (013).

**Rationale**:
- Presets only describe crops, which are a Media concern. Keeping them in Media avoids a
  cross-module call (Principle I) and lets the crop handler resolve a preset inside its
  own `DbContext`.
- One row with one `jsonb` list matches the "save the list" interaction (reorder, hide,
  rename together), makes conflict detection one comparison, and fits ≤ 56 entries.
- `jsonb` is the constitution's storage for structured documents.

**Alternatives considered**:
- *A row per preset, plus a hidden-built-ins table and an order column.* Rejected. It needs
  three tables and multi-row conflict detection for a list of at most 56 entries.
- *In Sites settings.* Rejected. Media would have to read another module's tables, or
  every crop would need a contract call.

## IP-10 The dialog's image and preview

**Decision**:
- The dialog draws the largest existing variant that is no wider than 1,920 pixels
  (`variantUrl(file, w)`), falling back to the original for files without variants. It
  maps the frame to source pixels by `source = display × (W₀ / displayedWidth)`. The
  variant has the same proportions (013 FR-021), so the mapping is exact up to rounding,
  and the server works in source pixels anyway.
- The preview is CSS only: a box with the target's proportions shows the same image,
  positioned and scaled so that the frame's area fills it. There is no canvas and no
  second download.

**Rationale**: SC-002 (2 seconds to a usable frame) on a 24 MP photo. The variants exist
for exactly this purpose (013 FR-028).

## IP-11 The crop frame, pointer and keyboard (FR-004, FR-028)

**Decision**: one in-house component, `CropFrame.vue`, with no new dependency.
- **Pointer and touch**: Pointer Events with `setPointerCapture`. Dragging inside the
  frame moves it, the eight handles resize it (the corner handles only, when the ratio is
  locked), and a "Zoom" range input scales the frame about its centre ("zoom" in the spec
  means a smaller frame shows less of the image, larger).
- **Keyboard**: the frame is a focusable `role="group"` with an `aria-describedby` help
  text.
  - Arrow keys move it 1 source pixel, and Shift+Arrow moves it 10.
  - `+`/`-` (and Ctrl/⌘+Arrow) resize it about its centre, by 1 or 10 pixels with Shift.
  - Home centres it, and End makes it as large as fits.
- **Numeric fields**: four labelled number inputs (X, Y, Width, Height, in source
  pixels) are the precise alternative to dragging. Height follows Width when the ratio is
  locked.
- **Announcements**: a polite live region announces "Crop 1,920 × 600 at 120, 340",
  debounced to 500 ms so that holding a key is not noisy.
- **Clamping**: all geometry goes through `cropGeometry.ts`: clamp inside the image, lock
  the ratio, fit and centre, and the result size by IP-03. It is unit-tested apart from
  the component.

**Rationale**: The editor canvas already does in-house pointer and keyboard work without a
library (011 ED-02). The numeric fields make FR-028 testable by axe and Playwright without
synthetic drags.

**Alternatives considered**: *cropperjs (MIT, about 40 KB).* Rejected (Principle XI). It
brings its own keyboard model that does not meet FR-028's source-pixel steps and
announcements, and its CSS would need overriding.

## IP-12 The derivation record (FR-013, FR-013a)

**Decision**:
- A table `media.file_derivations` has one row per cropped file, keyed by `file_id` (a
  foreign key to `media_files`, cascade on purge).
- It records:
  - `source_file_id` and `source_content_version`;
  - `preset_key` or `preset_name`;
  - the area, the target size or free crop, `enlarged` and `format`;
  - `attempt_id`.
- `source_file_id` has **no foreign key**, so purging or deleting the original leaves the
  row (FR-013), and the DTO shows `source: null` once the original is gone.
- The row is **removed when the cropped file's own contents are replaced** (013 replace).
  Its recorded crop no longer describes those bytes, and "Crop again" would mislead.
  Moving, renaming the alternative text, trashing and restoring keep it.
- "Crop again from original" (FR-013a) is admin-only:
  - it reads the derivation from the file DTO;
  - it opens the dialog on the source file;
  - when the source's `width`/`height` differ from the recorded upright size of
    `source_content_version`, it scales the area to the new size, then clamps and
    re-locks the ratio, and shows "The frame was adjusted to the new image";
  - when the recorded `preset_key` is no longer in the site list, or its size changed, it
    uses the recorded size as a custom size.
- The derivation stores the source's upright `width`/`height` at crop time, so that
  scaling needs no history lookup.

**Rationale**: As clarified. Separating it from `media_files` keeps the hot listing row
unchanged, and an absent row means "not a crop".

## IP-13 Testing strategy

- **Unit (server)**:
  - `CropPlanTests`: ratio tolerance, no-enlarge, the 16-pixel floor, the pixel limit and
    shrink-factor choice;
  - `ImagePresetListTests`: defaults, merging added and removed built-ins, name uniqueness
    ignoring case and accents, limits, built-ins immutable;
  - `CropEncodingGoldenTests`: each of the 8 EXIF orientations produces the expected
    upright crop; exact size; alpha kept for PNG and WebP and flattened for JPEG; no
    EXIF/GPS/ICC in the output; sRGB conversion; free crop without resampling;
  - `MediaFileNameTests` additions for preset names with path or control characters.
- **Shared vectors**: `tests/fixtures/media/crop-vectors.json` holds the inputs and
  expected results for IP-03 and IP-02 validation. Both `CropPlanTests` (C#) and
  `cropGeometry.spec.ts` (Vitest) read it, so the admin's preview never disagrees with the
  server's result.
- **Integration** (WebApplicationFactory and Testcontainers, Principle X):
  - `CropImageApiTests`: 201 with the expected size and folder; the original unchanged
    byte for byte (SC-004); a retry of the attempt returns 200 with the same id; a
    concurrent duplicate makes one file; 409 when the content version changed; 404 when
    trashed or deleted; `crop_unsupported` for animated images, GIF and documents;
    `invalid_crop`; 403 without upload and 404 for another site; `storage_full` through
    `FaultyStorage`; 423 during import; `busy` when the slots are exhausted;
  - `ImagePresetApiTests`: defaults; save; 409 on a stale revision; 403 for Editor; name
    clash; 50 limit; hide a built-in; Crop resolving a hidden preset key → 400;
  - `DerivationLifecycleTests`: purge the original → `source: null`; replace the crop →
    derivation gone; restore keeps it;
  - `MediaTransferPresetTests`: round trip; an archive without presets → defaults; the
    golden archive from before 070 imports;
  - `UpgradeFrom021Tests`: the migration on a snapshot, existing files unchanged
    (Principle III).
- **Admin (Vitest)**: `cropGeometry.spec.ts`, `CropFrame.spec.ts` (keyboard steps,
  announcements), `CropDialog.spec.ts` (modes, warnings, format switch, retry keeps the
  attempt), `ImagePresetsView.spec.ts`, and additions to `UploadArea.spec.ts`,
  `MediaDetailsPanel.spec.ts` and `MediaPickerDialog.spec.ts`.
- **e2e**: `tests/e2e/image-crop.spec.ts` covers upload, crop with Banner using the
  keyboard only, the new file in the folder, Crop again after replacing the original, the
  presets screen as Designer and read-only as Editor, and axe on the dialog and the
  screen (SC-006).
- **Performance**: `CropLatencyTests`, in the same category as `ThumbnailLatencyTests`,
  crops a 24 MP JPEG to Banner on the reference compose and asserts under 5 seconds
  (SC-002). SC-005 reuses the 013 interference harness, with 10 concurrent crops.

## IP-14 Permissions

**Decision**:
- A new capability `media.presets.manage`, site scope, granted to `Designer`. Administrator
  holds every capability, as always.
- Cropping declares `media.files.upload`. Reading presets declares `media.files.view`.
  Saving presets declares `media.presets.manage`.
- The preset list response carries `canManage`, and the file DTO gains `canCrop` (upload
  capability, image type supported, available, not animated). As with
  `canDelete`/`canReplace`, these are courtesies only, and the server re-checks.

**Rationale**: Clarification (Designers and Administrators). The name follows the module's
`media.<thing>.<verb>` pattern and never changes once shipped.

## IP-15 Archive

**Decision**: additive within media part version 1.
- A new optional entry `parts/media/image-presets.jsonl` holds zero or one line, the
  site's `entries` list. It is written only when the site has a stored row.
- `MediaFileRow` gains an optional `derivation` object, the IP-12 fields with
  `sourceFileId`.
- **Import**:
  - presets are restored when the entry exists (`HasLines`, already in `IArchiveReader`);
  - otherwise there is no row, which means the defaults (FR-026);
  - a derivation is kept as written, with `sourceFileId` remapped like any file id, or set
    to null when the source is not in the archive;
  - a list that fails validation (a hand-edited archive) is a check failure,
    `transfer.document_invalid`, and not a silent drop.
- `docs/contracts/site-archive.md` §4 lists the new entry and field.

**Rationale**:
- Archive JSON is read without `UnmappedMemberHandling.Disallow`, so a release from before
  070 ignores the new `derivation` property. The new entry is listed in the manifest, so
  it passes the integrity check and is never read. Such a release imports the site with
  default presets and ordinary files, and loses nothing else.
- No format bump is needed because nothing existing changes meaning.
