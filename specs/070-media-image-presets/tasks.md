---

description: "Task list for 070-media-image-presets"
---

# Tasks: Crop and Resize Images to Preset Sizes

**Input**: Design documents from `/specs/070-media-image-presets/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/media-api.yaml](./contracts/media-api.yaml), [contracts/site-archive-media.md](./contracts/site-archive-media.md), [quickstart.md](./quickstart.md)

**Tests**: Included. Constitution Principle X requires:
- integration tests for every endpoint (WebApplicationFactory and Testcontainers, never an
  in-memory provider);
- unit tests for domain logic;
- golden tests for image output.

The issue asks for unit, integration and end-to-end coverage. Within each story, test tasks
come first and **must fail** before the implementation starts.

**Organization**: tasks are grouped by user story (US1–US5 from spec.md), so each story can
be built and demonstrated on its own. Phase 2 holds what every story reads:
- the two extractions (`ImageSaveSettings`, `ImagingSlots`, `LibraryWriter`);
- the schema;
- the crop geometry;
- reading the preset list.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an incomplete task)
- **[Story]**: the user story the task belongs to (US1–US5)
- Every task names an exact file path

## Path Conventions

Shorthand used below:

- `MEDIA` = `src/Modules/Media/QuickBuilder.Media`
- `MEDIAC` = `src/Modules/Media/QuickBuilder.Media.Contracts`
- `ADMIN` = `src/admin/src`
- `CROP` = `src/admin/src/features/media/crop`
- `ADMINTESTS` = `src/admin/tests`
- `UTESTS` = `tests/QuickBuilder.UnitTests`
- `ITESTS` = `tests/QuickBuilder.IntegrationTests`
- `FIX` = `tests/fixtures`
- `E2E` = `tests/e2e`
- `DOCS` = `docs`

**Conventions**:
- **One geometry, two languages.** Area validation, ratio tolerance and result size exist
  only in `MEDIA/Domain/CropPlan.cs` (server) and `CROP/cropGeometry.ts` (admin). Both
  are tested against `FIX/media/crop-vectors.json` (research IP-02, IP-03, IP-13). No
  component or handler does its own geometry.
- **Results go through upload.** Encoded crop bytes are stored only through
  `UploadPipeline.StoreAsync` and recorded only through `LibraryWriter` (IP-05). There is
  no second write path.
- **One save-settings table.** Per-format encoder settings live only in
  `MEDIA/Imaging/ImageSaveSettings.cs`, used by `VariantEncoder` and `CropEncoder` (IP-04).
- **One processing bound.** Variants and crops both take `ImagingSlots` (IP-08). No new
  configuration key.
- **Logs** carry ids and preset keys, never file or preset names (003 FR-030).
- **Names are text.** File names, preset names and alternative text are rendered as text
  in the admin, never with `v-html`.
- **Error codes** follow `MEDIA/Infrastructure/MediaErrorResults.cs`. Validation is 400,
  `media.busy` 503, and `media.conflict` 409 (contracts/media-api.yaml).

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: test fixtures and shared vectors that later phases read.

- [X] T001 [P] Add crop fixtures to `FIX/media/ImageFixtures.cs`. Each is produced in code with NetVips, like the existing fixtures:
  - `OrientedPhotos`: eight 300 × 200 JPEGs with EXIF orientations 1–8, each with a distinct coloured quadrant so that upright output can be asserted;
  - `TransparentPng`: 600 × 600 with alpha;
  - `IccTaggedJpeg`: a Display P3 profile;
  - `GpsJpeg`: GPS EXIF;
  - `Photo24Mp`: 6,000 × 4,000, for latency.
- [X] T002 [P] Create `FIX/media/crop-vectors.json`. Each case has an `image` size, an `area`, a `target` (preset size, custom or `free`) and `enlarge`, and expects one of:
  - `{ valid: false, field }`;
  - `{ width, height, enlarged, reducedFrom }`.

  Cover: an exact fit; ratio drift of 1 pixel (accepted) and 2+ pixels (refused); an area too small with and without `enlarge`; the 16-pixel floor; 8,001; the pixel limit; free crop; out of bounds on each edge; zero sizes (IP-02, IP-03).

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: what every story needs. **No story work starts until this phase is done.**

### Extractions, behaviour unchanged (plan Risks)

- [X] T003 Extract the per-format save calls from `MEDIA/Imaging/VariantEncoder.cs` into `MEDIA/Imaging/ImageSaveSettings.cs`. It provides `static byte[] Save(Image image, OutputFormat format)` with JPEG q80, optimised and interlaced; PNG compression 6; WebP q80 effort 4; AVIF q55 effort 2; all with `keep: None`. Make `VariantEncoder` call it. `UTESTS/Media/VariantEncodingGoldenTests.cs` must pass unchanged.
- [X] T004 Extract the semaphore from `MEDIA/Variants/VariantService.cs` into a singleton `MEDIA/Variants/ImagingSlots.cs` (sized by `Media:Variants:MaxConcurrent`, with `Task<IDisposable?> TryEnterAsync(TimeSpan, CancellationToken)`), register it in `MEDIA/MediaModule.cs`, and inject it into `VariantService`. `ITESTS/Media/VariantProductionExactlyOnceTests.cs` and `VariantServingTests.cs` must pass unchanged.
- [X] T005 Extract the recording steps of `MEDIA/Features/UploadFile/UploadFile.cs` (insert the row, map the folder FK violation, remove bytes on failure, log, `ThumbnailQueue.Enqueue`, map the DTO) into `MEDIA/Features/UploadFile/LibraryWriter.cs` as `AddAsync(StoredUpload, siteId, userId, folderId, altText, Action<MediaDbContext>? sameTransaction, pathBase, ct)`. The `sameTransaction` hook lets a crop add its derivation row in the same save. Make `UploadFileHandler` use it. `ITESTS/Media/UploadFileTests.cs`, `UploadConsistencyTests.cs` and `UploadValidationTests.cs` must pass unchanged.

### Schema, capability, errors

- [X] T006 [P] Add `PresetsManage = "media.presets.manage"` (site scope, `[SystemRole.Designer]`) to `MEDIA/MediaCapabilities.cs` and `All` (IP-14).
- [X] T007 [P] Add the error definitions and status mapping to `MEDIA/Infrastructure/MediaErrorResults.cs`:
  - `media.crop_unsupported`, `media.invalid_crop` (with `field`), `media.crop_failed`, `media.preset_not_found`, `media.preset_invalid` (with `errors[]`), `media.preset_name_taken` (with `index` and `withIndex`) and `media.preset_limit`, all 400;
  - `media.busy`, 503, with `Retry-After: 2`.
- [X] T008 [P] Create the entity `MEDIA/Domain/ImagePresetListRow.cs` (`SiteId`, `Entries` as a JSON document, `Revision`, `UpdatedAtUtc`, `UpdatedBy`; `ISiteOwned`), following data-model.md §2.
- [X] T009 [P] Create the entity `MEDIA/Domain/FileDerivation.cs` with every column of data-model.md §3, `ISiteOwned`, and a factory `FileDerivation.For(...)`.
- [X] T010 Map both entities in `MEDIA/Infrastructure/MediaDbContext.cs`:
  - tables `image_preset_lists` and `file_derivations`;
  - `entries` as `jsonb`, and `revision` as the concurrency token;
  - the FK `file_derivations.file_id → media_files.id ON DELETE CASCADE`, and no FK on `source_file_id`;
  - the unique index `ix_file_derivations_site_attempt (site_id, attempt_id)`;
  - the global site filters.
- [X] T011 Generate the migration `MEDIA/Infrastructure/Migrations/<timestamp>_AddImagePresetsAndDerivations.cs` with `dotnet ef migrations add`, and check that it only creates the two tables and the index.
- [X] T012 Write `ITESTS/Media/UpgradeFrom021Tests.cs`, following `UpgradeFrom012Tests.cs`:
  - upload files, migrate Media back to `20261106012910_AddFileTrash`, then start the current app;
  - assert that every `media_files` row and its bytes are unchanged;
  - assert that `GET …/image-presets` returns the six defaults with `revision` 0 (Principle III, FR-027).

### Geometry and presets (read side)

- [X] T013 [P] Write `UTESTS/Media/CropPlanTests.cs`. It runs every case of `FIX/media/crop-vectors.json`, plus the JPEG shrink-factor choice (1, 2, 4 or 8 when the result is ≤ ½, ¼ or ⅛ of the area on both sides) (IP-03, IP-04).
- [X] T014 [P] Write `UTESTS/Media/ImagePresetListTests.cs`:
  - the defaults when there is no row, in §1 order with formats (Social share is `jpeg`);
  - `Normalise` appends missing built-ins and drops unknown keys;
  - `Validate`: every built-in exactly once and immutable; names 1–60 after trimming; uniqueness ignoring case and accents against English built-in names (`"square "` clashes with Square); 16–8,000; the pixel limit; formats; at most 50 custom; new ids generated (data-model.md §2).
- [X] T015 Implement `MEDIA/Domain/CropPlan.cs`: `Validate(imageW, imageH, area, target, maxPixels) → Result` and `Resolve(...) → (width, height, enlarged, reducedFrom, shrink)`, so that T013 passes.
- [X] T016 Implement `MEDIA/Domain/ImagePresets.cs`: `BuiltInPresets` (keys, English names, sizes, formats), the `OutputFormat` enum (`original`, `jpeg`, `png`, `webp`) and `ImagePresetList` (`Defaults`, `Normalise`, `Validate`, `Find(keyOrId)`, which skips hidden entries), so that T014 passes.
- [X] T017 Write `ITESTS/Media/ImagePresetApiTests.cs`, read cases only:
  - `GET /api/v1/media/sites/{siteId}/image-presets` returns the defaults, with `canManage` true for Designer and Administrator and false for Editor;
  - 404 for another site;
  - 403 without `media.files.view`.
- [X] T018 Implement the read slice in `MEDIA/Features/ImagePresets/ImagePresets.cs`: `GetImagePresetsQuery`, its handler (row or defaults, `Normalise`, `canManage` through `IAccessEvaluator`) and `ImagePresetsController.GetAsync` with `[RequireCapability(MediaCapabilities.View)]`, so that T017 passes.

### DTO and admin client

- [X] T019 Add `CanCrop` and `Derivation` (record types following contracts/media-api.yaml `Derivation`) to `MEDIAC/MediaFileDto.cs`. Fill them in `MEDIA/Infrastructure/MediaFileMapper.cs`:
  - `canCrop` = upload capability ∧ JPEG, PNG or WebP (or AVIF when `ImagingRuntime.AvifVariants`) ∧ not animated ∧ available ∧ `MetadataState == Recorded`;
  - `derivation` is loaded in one query per page of files;
  - `source` is resolved with one batched lookup of non-trashed files, and is null otherwise.
- [X] T020 [P] Extend `ADMIN/api/media.ts`:
  - types `OutputFormat`, `CropArea`, `CropTarget`, `CropRequest`, `CropResult`, `Derivation`, `ImagePreset` and `ImagePresetList`;
  - `MediaFile.canCrop` and `MediaFile.derivation`;
  - `mediaApi.crop(siteId, fileId, body)`, `mediaApi.getPresets(siteId)` and `mediaApi.savePresets(siteId, body)`.

  `crop` returns `{ file, created }` from 201 or 200, and surfaces `Retry-After` on 503.
- [X] T021 [P] Write `ADMINTESTS/media/cropGeometry.spec.ts`. It imports `FIX/media/crop-vectors.json` (adjust the Vitest `server.fs.allow` if needed) and also covers `fitCentred`, `clampMove`, `resizeLocked`, `scaleArea(oldSize, newSize)` and display-to-source mapping (IP-10, IP-11, IP-12).
- [X] T022 Implement `CROP/cropGeometry.ts` (`validate`, `resolve`, `fitCentred`, `clampMove`, `resizeLocked`, `resizeFree`, `scaleArea`, `toSource` and `toDisplay`), mirroring `CropPlan.cs`, so that T021 passes.
- [X] T023 [P] Add the shared i18n keys to `ADMIN/i18n/en.json`:
  - `media.presets.builtin.{banner,social,square,portrait,card,thumbnail}`;
  - `media.crop.action` ("Crop and resize");
  - `media.errors.{crop_unsupported,invalid_crop,crop_failed,busy,preset_not_found,preset_invalid,preset_name_taken,preset_limit}`.

**Checkpoint**: the existing media suites are green, the migration and upgrade test pass, both geometry suites pass the same vectors, and `GET image-presets` works.

---

## Phase 3: User Story 1 - Cropping an existing image to a preset size (Priority: P1) 🎯 MVP

**Goal**: from an image's details, crop it to a preset and save a new file next to it. The
original stays untouched, and "Made from" and "Crop again from original" work.

**Independent Test**: quickstart.md §2 and §6. Crop a 4,000 × 3,000 photo to Banner, then
check:
- the new file is 1,920 × 600, in the same folder, with the alternative text pre-filled and
  "Made from";
- the original is byte-identical;
- the new file is usable in an Image block, with variants.

### Tests for User Story 1 ⚠️

- [X] T024 [P] [US1] Write `UTESTS/Media/CropEncodingGoldenTests.cs`:
  - for each of the eight `OrientedPhotos`, a crop of the upright top-left quadrant gives that quadrant's colour (IP-04);
  - exact output sizes;
  - Lanczos3 downscale against a stored size and hash tolerance;
  - JPEG shrink-on-load used when allowed (the same pixels within tolerance as without);
  - no EXIF, GPS, XMP or ICC in the output (read back with NetVips);
  - `IccTaggedJpeg` converted to sRGB;
  - free crop byte-identical in pixels to `ExtractArea`;
  - a cancelled token throws `OperationCanceledException`.
- [X] T025 [P] [US1] Write `ITESTS/Media/CropImageApiTests.cs` for preset targets (contracts/media-api.yaml `cropMediaFile`):
  - 201 with `Location` and a `CropResult` of exactly 1,920 × 600 in the original's folder, with the original's alternative text, `derivation.preset.key = banner`, and `canCrop`;
  - the original's bytes (SHA-256), address, dimensions, alternative text and usage unchanged (SC-004);
  - the new file has a thumbnail within 5 seconds and serves a 640 variant;
  - a too-small area gives `reducedFrom`, and with `enlarge` the exact size;
  - the same `attemptId` twice gives 201 then 200 with the same id, and one row;
  - the same new `attemptId` sent concurrently 5 times gives one file and no orphan bytes after `MediaOrphanSweepService` runs;
  - a stale `expectedContentVersion` gives 409;
  - trashed or deleted gives 404, and another site 404;
  - an Editor without `media.files.upload` (a custom grant) gives 403;
  - `anim.gif`, an animated WebP, a PDF or `metadataState` unreadable gives `crop_unsupported`;
  - a hidden or unknown preset gives `preset_not_found`;
  - an area out of bounds or a ratio mismatch gives `invalid_crop` with `field`;
  - `FaultyStorage` gives `storage_full` 507 and `storage_unavailable` 503;
  - an import holding the site lock gives 423;
  - `ImagingSlots` exhausted (`MaxConcurrent` 1 with a held slot and a short timeout) gives 503 `media.busy` with `Retry-After`;
  - the folder deleted mid-save gives `placedAtTopLevel: true` at the top level;
  - an encoder test double that blocks past `Media:Variants:Timeout` gives 400 `crop_failed`, with no new row and no stored bytes (FR-016);
  - the original's bytes removed from storage behind its row give `crop_unsupported`, with nothing created (IP-04).
- [X] T026 [P] [US1] Write `ITESTS/Media/DerivationLifecycleTests.cs`:
  - moving, editing the alternative text, trashing and restoring the crop keep its derivation;
  - replacing the **crop's** contents removes it (IP-12);
  - replacing, trashing or purging the **original** leaves the crop unchanged with `derivation.source` null when trashed or purged, and the original's name when only replaced;
  - purging the crop cascades the derivation row.
- [X] T027 [P] [US1] Write `ADMINTESTS/media/CropFrame.spec.ts`:
  - Arrow keys move 1 source pixel and Shift+Arrow 10, clamped at the edges;
  - `+`, `-` and Ctrl+Arrow resize about the centre with the ratio kept;
  - Home centres and End maximises;
  - the four number fields round-trip and lock height to width;
  - the live region text is debounced;
  - pointer drag and corner-handle resize go through `cropGeometry` (synthetic pointer events);
  - Zoom slider scaling;
  - `role="group"` with a description (FR-004, FR-028).
- [X] T028 [P] [US1] Write `ADMINTESTS/media/CropDialog.spec.ts`, preset mode:
  - presets listed in order without hidden ones;
  - choosing one fits the frame and shows "Result W × H";
  - the small-area warning, then the Enlarge checkbox and its quality warning;
  - the suggested name `team-banner-hero-1920x600.jpg` (from `suggestedName.ts`) is editable;
  - the alternative text is pre-filled and editable;
  - saving sends the right `CropRequest`;
  - a retry after 503 reuses the `attemptId`, and a changed input makes a new one;
  - the 409 message;
  - the 404 message;
  - success emits `saved` with the new file and offers "Open";
  - a result with `placedAtTopLevel: true` says the file went to the top level because the folder no longer exists.
- [X] T029 [P] [US1] Write `ADMINTESTS/media/MediaDetailsPanel.spec.ts`:
  - "Crop and resize" is shown only when `canCrop`;
  - "Made from <name>" is a link when `derivation.source` is set, and plain text otherwise;
  - "Crop again from original" is shown only when the source exists and the user can upload, and opens the dialog on the source with the recorded settings: the area scaled and the notice shown when the source size changed; a custom size when the preset is gone or resized (FR-013a).

### Implementation for User Story 1

- [X] T030 [US1] Implement `MEDIA/Imaging/CropEncoder.cs` (`ICropEncoder.EncodeAsync(Stream original, MediaFileType type, CropPlan plan, OutputFormat format, ct)`), following research IP-04:
  - sequential or random access by EXIF orientation;
  - JPEG `shrink`;
  - `Autorot`, `ExtractArea`, then `Resize` with Lanczos3;
  - `IccTransform("srgb")` when there is a profile;
  - `Flatten` onto white for JPEG with alpha;
  - `ImageSaveSettings.Save`;
  - `SetProgress` for cancellation;
  - `VipsException` mapped to `CropEncodingException`.

  Register it in `MEDIA/MediaModule.cs`. This makes T024 pass.
- [X] T031 [US1] Implement `MEDIA/Features/CropImage/CropImage.cs`:
  - `CropImageCommand` and the request DTO, matching `CropRequest`;
  - the handler, in the data-model.md §4 order:
    - attempt lookup → 200;
    - find the source → `crop_unsupported`, then the version check;
    - resolve the target through `ImagePresetList.Find`;
    - `CropPlan.Validate` and `Resolve`;
    - `ImagingSlots.TryEnterAsync` within `Media:Variants:Timeout` (`busy` when it runs out);
    - open the original from `IFileStorage` and `CropEncoder` (`crop_failed`);
    - build the name (FR-011, extension from the format) and `UploadPipeline.StoreAsync` with a `MemoryStream`;
    - `LibraryWriter.AddAsync` with the `FileDerivation` in the same save;
    - on a unique violation of `ix_file_derivations_site_attempt`, remove the bytes and return the winner with 200;
    - on the folder FK violation, retry at the top level with `placedAtTopLevel`;
  - `CropImageController.PostAsync` on `api/v1/media/sites/{siteId:guid}/files/{fileId:guid}/crops` with `[RequireCapability(MediaCapabilities.Upload)]`, 201 with `Location` or 200.

  Log ids and the preset key only. This makes T025 pass.
- [X] T032 [US1] In `MEDIA/Features/ReplaceFile/ReplaceFile.cs`, delete the replaced file's own `FileDerivation` in the same transaction (IP-12), so that the replace part of T026 passes. Confirm that the cascade and trash cases of T026 pass with no further change.
- [X] T033 [P] [US1] Implement `CROP/suggestedName.ts`: `<stem>-<slug(preset name or "crop")>-<w>x<h>.<ext of format>`, with the slug from the displayed (translated) preset name, cleaned like `MediaFileName`.
- [X] T034 [US1] Implement `CROP/CropFrame.vue`, as specified in research IP-11:
  - Pointer Events with capture: move inside the frame, eight handles (corners only when locked) and a Zoom range;
  - keyboard: Arrow, Shift+Arrow, `+`/`-`, Ctrl/⌘+Arrow, Home and End;
  - X, Y, Width and Height number inputs with labels, in source pixels;
  - a polite live region debounced to 500 ms.

  It has `v-model:area`, props `imageSize`, `displaySize` and `ratio | null`, and all maths in `cropGeometry`. This makes T027 pass.
- [X] T035 [US1] Implement `CROP/CropDialog.vue` (a modal `dialog` with a focus trap, following `ReplaceDialog.vue`):
  - it loads presets with `getPresets` and draws the largest variant ≤ 1,920 (IP-10) with a CSS preview box;
  - it has a preset list (hidden ones left out), the result size line, the small-area warning, and the Enlarge checkbox with its quality warning;
  - it has name and alternative-text fields;
  - it keeps an `attemptId` per IP-07, and saves with `mediaApi.crop`;
  - it maps errors to `media.errors.*` and handles 409, 404 and 503 (keeping the crop);
  - it emits `saved(file: CropResult)`, and announces `placedAtTopLevel` when set;
  - it takes an optional `initial` (a recipe for Crop again).

  Leave a slot for the mode switch that US3 fills. This makes T028's preset cases pass.
- [X] T036 [US1] Wire up `ADMIN/features/media/MediaDetailsPanel.vue` and `MediaLibraryView.vue`:
  - a "Crop and resize" button when `file.canCrop`, which opens `CropDialog`;
  - after saving, insert the new file into the list and announce it;
  - a "Made from" line (a `RouterLink` to the source's details, or text);
  - "Crop again from original", which loads the source with `mediaApi.get`, builds `initial` with `cropGeometry.scaleArea`, and falls back to a custom size when the preset is gone or resized.

  This makes T029 pass.
- [X] T037 [P] [US1] Add the US1 strings to `ADMIN/i18n/en.json`: `media.crop.{title,presets,result,smallArea,enlarge,enlargeWarning,name,altText,save,saved,open,placedAtTopLevel,changed,notFound,busy,madeFrom,cropAgain,frameAdjusted,frame.help,frame.announce,fields.x,fields.y,fields.width,fields.height,zoom}`.

**Checkpoint**: quickstart §2 and §6 pass by hand. US1 alone is a shippable MVP.

---

## Phase 4: User Story 2 - Cropping right after upload (Priority: P1)

**Goal**: each finished image upload offers Crop and resize. In the editor's picker, the
crop becomes the selection.

**Independent Test**: quickstart.md §3. Upload two photos and a PDF: only the photos offer
Crop. Cropping from a row adds the file without a reload. In the picker, the crop is
selected.

### Tests for User Story 2 ⚠️

- [X] T038 [P] [US2] Write `ADMINTESTS/media/UploadArea.spec.ts`:
  - finished rows with `canCrop` show "Crop and resize", and failed, document and animated rows do not;
  - opening it while other uploads run leaves them running;
  - saving emits `uploaded` with the cropped file, so the list adds it.
- [X] T039 [P] [US2] Write `ADMINTESTS/media/MediaPickerDialog.spec.ts`: after uploading and cropping inside the picker, the picker's selection is the cropped file's id, not the original's (FR-017).
- [X] T040 [P] [US2] Add a case to `ITESTS/Media/CropImageApiTests.cs`: the `social` preset with no `format` returns `image/jpeg` and a `.jpg` name, even for a PNG original (FR-018, IP-06).

### Implementation for User Story 2

- [X] T041 [US2] Update `ADMIN/features/media/UploadArea.vue`:
  - keep the stored `MediaFile` on each done `Item`;
  - render a "Crop and resize" button on rows whose file has `canCrop`, which opens `CropDialog`;
  - on `saved`, `emit('uploaded', result)`.

  This makes T038 pass.
- [X] T042 [US2] Update `ADMIN/features/media/MediaPickerDialog.vue` (and `MediaBrowser.vue` if it owns the upload area there): when a crop is saved inside the picker, select the cropped file. This makes T039 pass.
- [X] T043 [US2] Confirm that `MEDIA/Features/CropImage/CropImage.cs` applies the preset's default format when `format` is absent (data-model.md §4), so that T040 passes.

**Checkpoint**: quickstart §3 passes. US1 and US2 together are the P1 scope.

---

## Phase 5: User Story 3 - Custom sizes and free cropping (Priority: P2)

**Goal**: custom W × H and free crop in the dialog, and the output format choice with the
transparency warning.

**Independent Test**: quickstart.md §4. Custom 728 × 90 gives exactly that. Free crop of
2,000 × 1,500 gives exactly that. Out-of-range values are refused. JPEG from a transparent
PNG warns and flattens.

### Tests for User Story 3 ⚠️

- [X] T044 [P] [US3] Add cases to `ITESTS/Media/CropImageApiTests.cs`:
  - a custom 728 × 90 gives exactly that;
  - free crop gives the area size, and `enlarge` is ignored;
  - sizes 15, 8,001, non-integer or over the pixel limit give `invalid_crop` with `field`;
  - `format: png` from a JPEG gives PNG, and `format: jpeg` from `TransparentPng` gives a JPEG with white corners;
  - with `ImagingRuntime.AvifVariants` false, an AVIF original is `canCrop: false` and any crop request gives `crop_unsupported` (IP-06);
  - the submitted `fileName` extension is replaced by the format's.
- [X] T045 [P] [US3] Add cases to `ADMINTESTS/media/CropDialog.spec.ts`:
  - the mode switch (Preset, Custom size, Free crop);
  - custom fields with range messages and Save disabled until valid;
  - free mode unlocks the ratio, and the result line equals the area;
  - the format select defaults from the preset, "Same as original" otherwise;
  - the JPEG plus alpha warning;
  - the suggested name's extension follows the format;
  - with every preset hidden, the dialog opens in Custom size.

### Implementation for User Story 3

- [X] T046 [US3] Extend `CROP/CropDialog.vue`:
  - mode radio buttons (Preset, Custom size, Free crop) and custom width and height inputs (16–8,000, `inputmode="numeric"`, with messages from `cropGeometry.validate`);
  - free mode passes `ratio: null` to `CropFrame`;
  - an output-format select (Same as original, JPEG, PNG, WebP), pre-selected from the preset;
  - the transparency warning when the file is PNG, WebP or AVIF and JPEG is chosen (the alpha is known from the content type; a JPEG never has alpha).

  This makes T045 pass.
- [X] T047 [US3] Confirm that `MEDIA/Features/CropImage/CropImage.cs` and `CropEncoder.cs` cover custom, free and format conversion without new code paths, fixing any gaps, so that T044 passes.
- [X] T048 [P] [US3] Add the US3 strings to `ADMIN/i18n/en.json`: `media.crop.{mode.preset,mode.custom,mode.free,custom.width,custom.height,custom.range,format,format.original,format.jpeg,format.png,format.webp,transparencyWarning}`.

**Checkpoint**: quickstart §4 and §5 pass.

---

## Phase 6: User Story 4 - Managing the site's presets (Priority: P2)

**Goal**: Designers and Administrators edit the site's preset list. Everyone else sees it
read-only, and the dialog follows it.

**Independent Test**: quickstart.md §7. Add, rename, resize, reorder, hide and delete as a
Designer. The Editor sees the result read-only and in the dialog. A concurrent save is
refused with the current list. Another site keeps the defaults.

### Tests for User Story 4 ⚠️

- [X] T049 [P] [US4] Add write cases to `ITESTS/Media/ImagePresetApiTests.cs`:
  - `PUT` as Designer saves, returns `revision` 1, and the order, hidden flags and new ids round-trip; Administrator too;
  - an Editor gets 403;
  - a stale `expectedRevision` gets 409 with `current`;
  - two concurrent first saves give one 200 and one 409;
  - a missing, duplicate or modified built-in gives `preset_invalid`;
  - a name clash ignoring case and accents gives `preset_name_taken` with `index` and `withIndex`;
  - 51 custom presets give `preset_limit`;
  - sizes out of range give `preset_invalid`;
  - a crop with a just-hidden preset gives `preset_not_found`;
  - deleting a custom preset leaves files cropped with it unchanged, still with `preset.name`;
  - another site is unaffected;
  - 423 during an import.
- [X] T050 [P] [US4] Write `ADMINTESTS/media/ImagePresetsView.spec.ts`:
  - it lists built-ins with translated names and custom presets in order;
  - add, edit, delete, a "Hide" switch on built-ins, and reorder with Move up and Move down buttons (a keyboard equivalent, no drag-only);
  - client-side validation mirrors the server's (names 1–60, uniqueness against the displayed names, 16–8,000);
  - Save sends `expectedRevision`;
  - a 409 shows the current list with a message;
  - read-only when `canManage` is false;
  - names rendered as text.
- [X] T051 [P] [US4] Add a case to `ADMINTESTS/media/CropDialog.spec.ts`: in Custom size, "Save as site preset" appears only when `canManage`, and asks for a name and calls `savePresets` (Story 3 scenario 4).

### Implementation for User Story 4

- [X] T052 [US4] Add the write slice to `MEDIA/Features/ImagePresets/ImagePresets.cs`:
  - `SaveImagePresetsCommand` and its handler: validate with `ImagePresetList.Validate`; compare `expectedRevision`; insert or update the row (increment `Revision`, set `UpdatedAtUtc` and `UpdatedBy`); treat a PK clash on a first insert or a concurrency failure as `media.conflict` with `current`;
  - `ImagePresetsController.PutAsync` with `[RequireCapability(MediaCapabilities.PresetsManage)]`.

  This makes T049 pass.
- [X] T053 [US4] Implement `ADMIN/features/media/ImagePresetsView.vue`, add the route `/sites/:siteId/media/presets` (name `site-media-presets`) in `ADMIN/app/router.ts`, and add an "Image presets" link in `ADMIN/features/media/MediaLibraryView.vue`. This makes T050 pass.
- [X] T054 [US4] Add "Save as site preset" to `CROP/CropDialog.vue` in Custom size when `canManage`. It appends a custom entry and saves with the loaded revision; on 409 it reloads and tells the member. This makes T051 pass.
- [X] T055 [P] [US4] Add the US4 strings to `ADMIN/i18n/en.json`: `media.presets.{title,link,add,name,width,height,format,hide,show,moveUp,moveDown,delete,save,saved,readOnly,conflict,nameTaken,limit,builtIn,saveAsPreset}`.

**Checkpoint**: quickstart §7 passes.

---

## Phase 7: User Story 5 - Presets travel with the site (Priority: P3)

**Goal**: export and import carry the preset list and the crop records. Older archives
import with defaults.

**Independent Test**: quickstart.md §8. A round trip keeps presets and "Made from", and
`0.2.qbsite` imports with defaults.

### Tests for User Story 5 ⚠️

- [X] T056 [P] [US5] Write `ITESTS/Media/MediaTransferPresetTests.cs`:
  - export a site with two custom presets, one hidden built-in and a crop, then import it as a new site; the presets match exactly, the crop's `derivation.source` points to the **imported** original, and the crop has a new `attemptId`;
  - export a crop without its original (the original purged) and import it, giving `source` null;
  - an archive whose `image-presets.jsonl` fails validation is refused at check with `transfer.invalid_rows` and nothing is applied;
  - a site that never saved presets writes no `image-presets.jsonl`.
- [X] T057 [P] [US5] Extend `ITESTS/Transfer/ArchiveFromPreviousReleaseTests.cs`: importing `FIX/archives/0.2.qbsite` gives the six default presets and no derivations (FR-026, SC-007).

### Implementation for User Story 5

- [X] T058 [US5] In `MEDIA/Features/Transfer/MediaArchivePart.cs`:
  - write `image-presets.jsonl` (one line, `{entries}`) when the site has a row;
  - add an optional `Derivation` record to `MediaFileRow`, filled from `file_derivations` (one query, a dictionary by file id), following contracts/site-archive-media.md.
- [X] T059 [US5] In `MEDIA/Features/Transfer/MediaArchivePart.Import.cs`:
  - check: when `HasLines(media, image-presets)`, validate it with `ImagePresetList.Validate` and report `transfer.invalid_rows` on failure;
  - apply: insert the row with `revision` 1;
  - insert each row's derivation with a new `attempt_id`, and `source_file_id` remapped through `context.Ids.Remap(ArchiveKinds.MediaFile, …)` when the source is in the archive, otherwise null.

  Together with T058, this makes T056 and T057 pass.
- [X] T060 [US5] Update `DOCS/contracts/site-archive.md` §4 with the new entry and field, from contracts/site-archive-media.md, and add `FIX/archives/070-presets.qbsite` produced by T056's export (with `FIX/archives/README.md` describing it).

**Checkpoint**: quickstart §8 passes. Every story is complete.

---

## Phase 8: Polish & Cross-Cutting Concerns

- [X] T061 [P] Write `E2E/specs/image-crop.spec.ts`, with a page object in `E2E/pages/media.ts`:
  - Editor: upload a photo, crop to Banner using the **keyboard only** (Tab to the frame, arrows, number fields, Enter on Save), then assert the new file in the folder and "Made from";
  - replace the original, then Crop again;
  - Designer: add a preset and hide one; Editor: the screen is read-only and the dialog follows it;
  - run axe on the dialog (each mode) and on the presets screen, with no new entries in `E2E/a11y-exceptions.json` (SC-006);
  - on a 24 MP photo, the time from clicking "Crop and resize" to the frame being focusable and the preview image loaded is under 2 seconds (SC-002).
- [X] T062 [P] Write `ITESTS/Media/CropLatencyTests.cs` (`[Trait("Category", "Performance")]`, like `ThumbnailLatencyTests.cs`):
  - a 24 MP JPEG to Banner saves in under 5 seconds;
  - the dialog's image (the ≤1,920 variant) is served in under 2 seconds after upload (SC-002);
  - 10 concurrent crops, measuring library listing p95 against the 013 limit and counting `busy` answers as the only refusals (SC-005);
  - peak working set recorded for a rotated 24 MP crop (plan Risks).
- [X] T063 [P] Update `DOCS/operators/operations/media.md` (FR-030):
  - cropping and resizing; the built-in presets; managing site presets and that it needs Designer or Administrator (`media.presets.manage`);
  - the no-enlargement rule; results drop camera details and location and are sRGB;
  - output formats; Crop again; export and import.
- [X] T064 [P] Update `DOCS/operators/reference/configuration.md`: `Media:Variants:MaxConcurrent` and `Media:Variants:Timeout` also bound crops (IP-08).
- [X] T065 [P] Add the release-note fragment `DOCS/releases/unreleased/70-media-image-presets.md`, following `DOCS/releases/TEMPLATE.md`, with plan.md's upgrade note.
- [X] T066 Run `./qb.ps1 test`: .NET build with warnings as errors, analyzers, `dotnet format --verify-no-changes`, unit, architecture and integration tests, and admin lint, types and Vitest. Fix everything it reports.
- [ ] T067 Walk through quickstart.md §2–§9 on `./qb.ps1 start`, and record the results in `specs/070-media-image-presets/quickstart-results.md`, as earlier features do.

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: no dependencies. T001 and T002 run in parallel.
- **Foundational (Phase 2)**: needs Phase 1. It **blocks every story**.
  - The extractions run in order, T003 → T004 → T005 (they touch neighbouring
    registrations), and each keeps the existing suites green before moving on.
  - T008 and T009 → T010 → T011 → T012.
  - T013 → T015, T014 → T016 → T017 → T018, and T021 → T022.
  - T019 needs T009 and T010. T020 and T023 are independent.
- **US1 (Phase 3)**: needs Phase 2. This is the MVP.
- **US2 (Phase 4)**: needs US1's `CropDialog` (T035).
- **US3 (Phase 5)**: needs US1's `CropDialog` (T035) and `CropImage` (T031). It is
  independent of US2.
- **US4 (Phase 6)**: the server half (T049, T052) needs only Phase 2, and the screen
  (T050, T053) needs only Phase 2 plus T020. T051 and T054 need US3's custom mode (T046).
- **US5 (Phase 7)**: needs Phase 2. Its derivation half needs T031, which creates
  derivations to export.
- **Polish (Phase 8)**: after the stories it covers. T061 needs US1, US2 and US4.

### Within Each Story

- Tests first, and they must fail.
- Server: domain, then encoder, then handler and controller. Admin: geometry, then frame,
  then dialog, then entry points.
- Each story's checkpoint quickstart section passes before the next priority starts.

### Parallel Opportunities

- Phase 1: T001 and T002.
- Phase 2: T006, T007, T008 and T009 together; T013, T014 and T021 together; T020 and T023
  at any point.
- US1: every test task, T024–T029, together. Then T030 (server) and T033 and T034 (admin)
  together.
- US2–US4: different people can take them once US1's dialog lands. US4's server and
  screen work can even start in parallel with US1.
- Polish: T061–T065 together.

---

## Parallel Example: User Story 1

```text
# All US1 tests at once (different files):
T024 UTESTS/Media/CropEncodingGoldenTests.cs
T025 ITESTS/Media/CropImageApiTests.cs
T026 ITESTS/Media/DerivationLifecycleTests.cs
T027 ADMINTESTS/media/CropFrame.spec.ts
T028 ADMINTESTS/media/CropDialog.spec.ts
T029 ADMINTESTS/media/MediaDetailsPanel.spec.ts

# Then server and admin in parallel:
T030 MEDIA/Imaging/CropEncoder.cs      |  T033 CROP/suggestedName.ts
T031 MEDIA/Features/CropImage/…        |  T034 CROP/CropFrame.vue → T035 CropDialog.vue → T036 details wiring
T032 MEDIA/Features/ReplaceFile/…      |  T037 i18n
```

## Parallel Example: Foundational

```text
T006 capability  |  T007 errors  |  T008 preset entity  |  T009 derivation entity
T013 CropPlanTests  |  T014 ImagePresetListTests  |  T021 cropGeometry.spec.ts
T020 admin API types  |  T023 i18n base
```

---

## Implementation Strategy

### MVP first (User Story 1)

1. Phases 1 and 2. The extractions land first, with the existing suites green.
2. Phase 3 (US1).
3. **Stop and validate**: quickstart §2 and §6. This is demoable: crop any library image to
   a built-in preset, keeping the original.

### Incremental delivery

1. Add US2 (crop at upload, the picker selection). This completes the P1 scope.
2. Add US3 (custom size, free crop, formats).
3. Add US4 (site presets).
4. Add US5 (export and import).
5. Polish: e2e, performance, docs and the quickstart walk-through.

Every step leaves the product shippable, with no feature flag (plan, Principle XI).

### One PR

Following the constitution's "one feature = one PR" rule, and the habit of bundling related
work into one PR, all phases land on `070-media-image-presets` as one pull request that
closes #70.
- Commits follow the phases.
- The extraction commits (T003–T005) come first, so a reviewer can see that they change no
  behaviour.

## Implementation notes (deviations from the task text)

Recorded during `/speckit-implement`, so the tasks above can still be read as written:

- **The picker chooses a croppable upload only when asked** (T041, T042). Before 070 the picker
  chose every upload the moment it was stored, which would close it before Crop and resize
  could be used. Now an uploaded image that can be cropped offers **Use {name}** and **Crop and
  resize** on its row. A crop saved there is chosen (FR-017). Files that cannot be cropped
  (documents, GIFs, animated images) are still chosen at once. The picker cases are in
  `UploadArea.spec.ts` (mode `picker`) rather than a separate `MediaPickerDialog.spec.ts`:
  `MediaBrowser` only forwards the choice.
- **Crop again needs `canCrop`** (T036). The details panel shows both crop actions only when
  `canCrop` is true, which includes the upload capability. A cropped file that cannot itself be
  cropped (for example, dimensions not yet recorded) does not offer Crop again until it can.
- **`mediaApi.crop` returns the result only** (T020). The admin has no use for telling 201 from
  200, and `request<T>` does not expose the status.
- **Preset problems are under `problems`** (T007, T052). A `media.preset_invalid` refusal lists
  its problems as `problems: [{index, field, code}]`, not `errors`, because `errors` already
  means per-field validation messages in the admin's `ProblemDetails`.
- **Save bodies have their own entry type** (T052). `SavedPresetBody` has every member optional,
  because `[ApiController]` treats non-nullable members of the read DTO as required, and a
  built-in entry carries only its key and `hidden`.
- **Loading for orientations 3 and 4** (T030). They need random access too (a 180° turn and a
  vertical flip), so only orientations 1 and 2 are read top to bottom. research.md IP-04 is
  corrected.
- **Fixtures** (T001). There is no separate `GpsJpeg` or `Photo24Mp`. `RotatedPhoto` already
  carries EXIF and XMP, and `LargePhoto` is 24 MP.
- **The archive's refusal code** (T059). An invalid preset list is refused with the existing
  `transfer.document_invalid`, the code the design part uses, rather than a new
  `transfer.invalid_rows`. Built-ins are normalised on import, so an archive from a release with
  other built-ins still imports. Only custom entries that cannot be read refuse it.
- **No `070-presets.qbsite` fixture** (T060). `tests/fixtures/archives/` holds one archive per
  release of the seeded demo site, and `ArchiveFromPreviousReleaseTests` imports and renders
  every one. The round trip is in `MediaTransferPresetTests` instead. The case of a
  hand-edited archive with an invalid list (T056) is not an integration test: changing an entry
  breaks the manifest's hashes first. Its rules are `ImagePresetList.Validate`'s, which the unit
  tests cover.
- **AVIF without AVIF support** (T044) is not tested end to end: the test machine's libvips
  reads AVIF. `MediaFileMapper.IsCroppable` and the handler both refuse it when
  `ImagingRuntime.AvifVariants` is false.
- **Merge keeps the target's presets** (T059). A merge takes the archive's list only when the
  target site has never saved one. This is recorded in contracts/site-archive-media.md and
  docs/contracts/site-archive.md.
- **The e2e spec signs in as the administrator only** (T061). The harness has no
  Designer or Editor fixture, so the role cases are in `ImagePresetApiTests`,
  `ImagePresetsView.spec.ts` and `MediaDetailsPanel.spec.ts`. The e2e run found a contrast
  problem on the presets screen (the Built-in badge), which is fixed. Two screen names,
  `crop` and `media-presets`, were added to `SCREENS`.
- **Latency on the development machine** (T062): a banner from a 24 MP JPEG took 134 ms, a
  square from a rotated 24 MP JPEG 239 ms (peak working set +40 MiB), and the 1,920 px dialog
  image 504 ms. Ten concurrent crops made 10 files with none busy, with library listing p95 at
  97 ms. The reference-hardware numbers come from CI's Performance run.
- **Settings text** (T064). `configuration.md` is generated, so the note that crops share the
  variant limits is in the `[Setting]` descriptions in `MediaOptions.cs`, regenerated with
  `qb-docs settings generate`.
- **What the full run caught** (T066). Three failures were real, and all are fixed:
  - The request and response types were renamed to the module convention (`CropRequest`,
    `SaveImagePresetsRequest`, `ImagePresetResponse`, …), which the architecture rule allows
    to be public. The JSON is unchanged.
  - `MediaPartGoldenTests` now pins the new `derivation` field.
  - `MediaIsolationProbe` covers `POST …/files/{fileId}/crops`, which must answer 404 for
    another site's file.

  One timing test, `RichTextRenderPerformanceTests` (21.8 ms against a 20 ms budget), failed
  only while the e2e image build ran alongside it, and passes on an idle machine.
- **T067 stays open.** quickstart-results.md records what the automated suites showed, and
  what still needs a person in a browser.
