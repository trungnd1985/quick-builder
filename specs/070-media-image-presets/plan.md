# Implementation Plan: Crop and Resize Images to Preset Sizes

**Branch**: `070-media-image-presets` | **Date**: 2026-11-29 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `/specs/070-media-image-presets/spec.md`

**Issue**: #70. Open exceptions from earlier plans are unchanged. No new exception.

## Summary

Members who can upload get a **Crop and resize** dialog on images. It is reachable from the
details panel, from each finished upload row, and from the editor's media picker. They pick
one of three targets:
- one of the site's presets;
- a custom size;
- free crop.

They then place a frame locked to the target's shape and save. The result is a **new
library file** in the original's folder, and the original is never touched. Sites get six
built-in presets, and Designers and Administrators can add their own, hide built-ins and
reorder the list.

The approach, detailed in [research.md](./research.md):
- **Processing on the server, from the original** (IP-01, IP-04).
  - The admin sends only the crop recipe, in upright source pixels (IP-02).
  - A new `CropEncoder` beside `VariantEncoder` loads with shrink-on-load, turns the image
    upright, crops, resizes with Lanczos3, converts to sRGB, flattens for JPEG and saves
    with `keep: None`.
  - Both encoders share one `ImageSaveSettings`.
- **Same checks as upload, by construction** (IP-05). The encoded bytes go through the
  existing `UploadPipeline.StoreAsync`, and the row is recorded through a `LibraryWriter`
  extracted from `UploadFileHandler`. The result gets a thumbnail, variants, the
  site-write gate (423 during import) and orphan clean-up for free.
- **No enlargement by default** (IP-03). One pure `CropPlan.Resolve`, in C# and
  TypeScript, decides the result size. Both are checked by shared `crop-vectors.json`, so
  the dialog's preview always matches the server.
- **Shared load limits** (IP-08). The variant service's semaphore becomes `ImagingSlots`,
  used by variants and crops alike, within `Media:Variants:Timeout`. Running out of time
  while waiting returns 503 `media.busy`. **No new configuration keys.**
- **Safe retries** (IP-07). A client `attemptId` has a unique index on the derivation row.
  A retry returns 200 with the same file.
- **Presets** (IP-09). One `media.image_preset_lists` row per site, holding an ordered
  `jsonb` list and a `revision`. A missing row means the defaults, so upgrading writes no
  data. Saving replaces the whole list, guarded by the revision (409 with the current list).
- **Derivations** (IP-12). `media.file_derivations` records the source, the recipe and the
  source's size at crop time, with no foreign key to the source. It drives "Made from"
  and "Crop again from original", and is removed when the cropped file's own contents are
  replaced.
- **Permissions** (IP-14). Cropping declares `media.files.upload`. A new capability,
  `media.presets.manage`, is granted to Designer.
- **Archive** (IP-15). An optional `parts/media/image-presets.jsonl` and an optional
  `derivation` on file rows, both additive within part version 1.
- **Admin**:
  - `CropDialog.vue` with an in-house `CropFrame.vue` (pointer, keyboard, numeric fields,
    announcements; IP-10, IP-11) and `cropGeometry.ts`;
  - `ImagePresetsView.vue` at `/sites/:siteId/media/presets`;
  - entry points in `UploadArea`, `MediaDetailsPanel` and `MediaPickerDialog`;
  - i18n strings.

## Technical Context

**Language/Version**: C# on .NET 10 (the Media module). TypeScript in strict mode with Vue
3.5 (the admin).

**Primary Dependencies**: existing only.
- Server: ASP.NET Core MVC, EF Core with Npgsql, and NetVips 3.2.0 with NetVips.Native
  8.18.7 (013 MV-09: `ExtractArea`, `Autorot`, `Resize`, `Flatten` and `IccTransform` are
  all in the shipped libvips).
- Admin: Vue 3, Pinia, vue-i18n.
- Tests: xUnit, Testcontainers, Vitest, Playwright and axe.
- **No new dependency.** cropperjs was considered and rejected (IP-11).

**Storage**:
- PostgreSQL `media` schema: two new tables (data-model.md §2, §3) from one migration,
  `AddImagePresetsAndDerivations`, with no backfill.
- Result bytes go through `IFileStorage` (local, S3 or Azure) under the existing
  `MediaStorageKeys`.

**Testing** (IP-13):
- `tests/QuickBuilder.UnitTests/Media/`: `CropPlanTests`, `ImagePresetListTests` and
  `CropEncodingGoldenTests`, plus additions to `MediaFileNameTests`;
- `tests/QuickBuilder.IntegrationTests/Media/`: `CropImageApiTests`,
  `ImagePresetApiTests`, `DerivationLifecycleTests`, `MediaTransferPresetTests`,
  `UpgradeFrom021Tests` and `CropLatencyTests` (Performance category);
- `src/admin/tests/media/`: `cropGeometry.spec.ts`, `CropFrame.spec.ts`,
  `CropDialog.spec.ts` and `ImagePresetsView.spec.ts`, plus additions to the UploadArea,
  details and picker specs;
- `tests/e2e/specs/image-crop.spec.ts`.

**Target Platform**: the single Docker image (linux amd64 and arm64), and Windows x64 for
development (NetVips.Native.win-x64). The admin runs in evergreen browsers, using Pointer
Events and `setPointerCapture`.

**Project Type**: web application. A modular monolith backend with an embedded Vue admin.

**Performance Goals**:
- SC-002: the dialog is usable within 2 seconds (it draws a ≤1,920 pixel variant), and a
  24 MP JPEG crop saves within 5 seconds on 2 vCPU (shrink-on-load, IP-04).
- SC-005: 10 concurrent crops keep 013's listing and render budgets, because crops share
  `ImagingSlots`.

**Constraints**:
- Originals are byte for byte immutable (003, FR-009).
- Results carry no EXIF, GPS or XMP data and are converted to sRGB (FR-006).
- Decoding stays inside 013's hardened loader allow-list and the pixel limit.
- Site isolation: every table carries `site_id` behind the global filter.
- No module other than Media changes.

**Scale/Scope**:
- ≤ 56 presets per site;
- 3 new operations on 2 routes (`POST …/crops`, `GET` and `PUT …/image-presets`), 2 new tables and 1 new
  capability;
- 2 new DTO fields;
- 4 new admin components and 1 new route.

## Constitution Check

*GATE: checked before Phase 0 and again after Phase 1.*

| # | Principle | How this plan complies |
|---|---|---|
| I | Modular Monolith with Vertical Slices | Everything is inside the Media module: new slices `Features/CropImage/` and `Features/ImagePresets/`, `Imaging/CropEncoder.cs`, and two tables in the `media` schema. Presets stay in Media, not Sites, so no cross-module read is added (IP-09). The archive part is Media's own. Thin controllers dispatch to `ICommandHandler`s, and handlers use `MediaDbContext` directly. No other module, contract or table is touched, and the architecture tests stay unchanged. |
| II | Easy to Install, Operate and Upgrade | **No configuration key**: crops reuse `Media:Variants:MaxConcurrent` and `Timeout` (IP-08). One automatic, forward-only migration. Works offline. |
| III | Upgrades Never Lose Data | The migration only adds tables, and an absent row means the defaults, so nothing is backfilled or rewritten. `UpgradeFrom021Tests` migrates a snapshot and checks that every file is unchanged. Archives from before 070 import with defaults, and a release from before 070 ignores the new archive data (IP-15). |
| IV | Pluggable Infrastructure | Result bytes go only through `IFileStorage`. The existing provider conformance suites cover them, since crops reuse the upload write path. Multi-instance: the attempt index and the preset revision are database-enforced, and slots are per instance, as for variants. |
| V | Multi-Site | Both new tables carry `site_id` with the global query filter. Crop and preset routes are site-scoped, with 002's not-found-versus-forbidden rule. A source from another site is not found. Storage keys stay namespaced by site. `CropImageApiTests` and `MediaSiteIsolationTests` cover it. |
| VI | Content Schemas Are Versioned Contracts | No page-schema or collection-schema change: a cropped file is an ordinary media reference. The site-archive contract changes additively within version 1, documented in `docs/contracts/site-archive.md` in the same PR ([contracts/site-archive-media.md](./contracts/site-archive-media.md)). The preset list `jsonb` is internal to Media and validated by one domain type. |
| VII | Draft and Published Are Separate | Media files are outside draft and publish, as since 003. A crop changes no page, and nothing reaches visitors until someone places the new file and publishes. |
| VIII | Rendering Is Server-Side, Cached, Invalidated | Rendering does not change. The new file is served and given variants by the existing paths. Creating a file invalidates nothing, because no page refers to it yet. |
| IX | Secure by Default | Every endpoint declares its capability, and the server re-checks; `canCrop` and `canManage` are courtesies only. Decoding stays behind 013's loader allow-list, `BlockUntrusted`, and the pixel limit checked **before** decoding. Area and size are bounds-checked server-side. Results drop GPS and EXIF. The result is re-validated as an upload. Preset and file names are cleaned and shown as text only. Logs carry ids and preset keys, never names (003 FR-030). |
| X | Test-First, Tests Always for Contracts | Integration tests for every new endpoint, with WebApplicationFactory and Testcontainers. Unit tests for `CropPlan` and `ImagePresetList`. Golden tests for the encoder across all EXIF orientations and formats. Shared C# and TypeScript vectors for the geometry. Archive round-trip and golden-archive tests. An upgrade test. e2e with axe (IP-13). |
| XI | Simplicity | No new dependency, no configuration key and no idempotency framework (one unique index). One list row instead of three tables. It reuses the upload pipeline and imaging runtime instead of a parallel path. Batch, smart crop, rotation and per-block focal points are deferred. Delivered in five independently demoable stories. No feature flag is needed, because every story is complete on merge. |

**Operator impact**:
- new configuration keys: **none**. The operator documentation states that
  `Media:Variants:MaxConcurrent` and `Media:Variants:Timeout` now also govern crops;
- migrations: **one**, `AddImagePresetsAndDerivations` (Media). It creates two tables and
  does not touch existing data;
- new dependencies: **none**;
- upgrade notes: "Images can be cropped and resized to preset sizes from the media
  library, and each crop is saved as a new file. Every site gets six built-in presets.
  Designers and Administrators can add their own under Media → Image presets. Existing
  files are unchanged. Crops share the variant concurrency and timeout settings."

**Gate: PASS** before Phase 0 and after Phase 1. Phase 1 added no exception.
- Extracting `LibraryWriter` and `ImagingSlots` is refactoring inside the module.
- The archive change is additive.

## Project Structure

### Documentation (this feature)

```text
specs/070-media-image-presets/
├── spec.md
├── plan.md                      # this file
├── research.md                  # IP-01 to IP-15
├── data-model.md
├── quickstart.md
├── contracts/
│   ├── media-api.yaml           # POST …/crops; GET/PUT …/image-presets; MediaFile additions
│   └── site-archive-media.md    # image-presets.jsonl; files.jsonl derivation
├── checklists/
│   └── requirements.md
└── tasks.md                     # /speckit-tasks, not created here
```

### Source Code (repository root)

```text
docs/contracts/site-archive.md                       # §4: new media entry and field (IP-15)

src/Modules/Media/QuickBuilder.Media/
├── MediaCapabilities.cs                             # + PresetsManage "media.presets.manage" (Designer)
├── Domain/
│   ├── ImagePresets.cs                              # NEW: BuiltInPresets, ImagePresetList (normalise, validate)
│   ├── ImagePresetListRow.cs                        # NEW: entity for media.image_preset_lists
│   ├── FileDerivation.cs                            # NEW: entity for media.file_derivations
│   └── CropPlan.cs                                  # NEW: area validation, result size (IP-02, IP-03)
├── Imaging/
│   ├── CropEncoder.cs                               # NEW: ICropEncoder over NetVips (IP-04)
│   ├── ImageSaveSettings.cs                         # NEW: per-format save settings, shared
│   └── VariantEncoder.cs                            # uses ImageSaveSettings
├── Variants/
│   ├── ImagingSlots.cs                              # NEW: the semaphore extracted from VariantService (IP-08)
│   └── VariantService.cs                            # takes ImagingSlots
├── Features/
│   ├── CropImage/CropImage.cs                       # NEW: command, handler, controller (POST …/crops)
│   ├── ImagePresets/ImagePresets.cs                 # NEW: get and save, controller
│   ├── UploadFile/UploadFile.cs                     # uses LibraryWriter
│   ├── UploadFile/LibraryWriter.cs                  # NEW: record row, clean up, log, enqueue thumbnail (IP-05)
│   ├── ReplaceFile/ReplaceFile.cs                   # removes the file's own derivation (IP-12)
│   └── Transfer/MediaArchivePart{,.Import}.cs       # presets entry; derivation on rows (IP-15)
├── Infrastructure/
│   ├── MediaDbContext.cs                            # two DbSets, jsonb mapping, site filters
│   ├── MediaErrorResults.cs                         # crop_unsupported, invalid_crop, crop_failed, busy (503),
│   │                                                #   preset_invalid, preset_name_taken, preset_limit, preset_not_found
│   ├── MediaFileMapper.cs                           # canCrop, derivation (source resolved live)
│   └── Migrations/<ts>_AddImagePresetsAndDerivations.cs   # NEW
└── MediaModule.cs                                   # registrations

src/Modules/Media/QuickBuilder.Media.Contracts/MediaFileDto.cs   # + CanCrop, Derivation (additive)

src/admin/src/
├── api/media.ts                                     # types; crop(), getPresets(), savePresets()
├── app/router.ts                                    # /sites/:siteId/media/presets
├── features/media/
│   ├── crop/cropGeometry.ts                         # NEW: mirrors CropPlan; fit, clamp, lock, scale
│   ├── crop/suggestedName.ts                        # NEW: FR-011 name, extension by format
│   ├── crop/CropFrame.vue                           # NEW: pointer, keyboard, numeric fields, live region
│   ├── crop/CropDialog.vue                          # NEW: targets, format, enlarge, preview, save and retry
│   ├── ImagePresetsView.vue                         # NEW: list editor, read-only without canManage
│   ├── UploadArea.vue                               # "Crop and resize" on finished image rows
│   ├── MediaDetailsPanel.vue                        # action, "Made from", "Crop again from original"
│   ├── MediaPickerDialog.vue                        # selects the cropped file (FR-017)
│   └── MediaLibraryView.vue                         # link to Image presets
└── i18n/en.json                                     # media.crop.*, media.presets.*, error texts

tests/
├── fixtures/media/crop-vectors.json                 # NEW: shared C# and TypeScript geometry vectors
├── fixtures/media/ImageFixtures.cs                  # + orientation 1–8 set, alpha PNG, ICC JPEG
├── fixtures/archives/070-presets.qbsite             # NEW
├── QuickBuilder.UnitTests/Media/{CropPlan,ImagePresetList,CropEncodingGolden}Tests.cs       # NEW
├── QuickBuilder.IntegrationTests/Media/{CropImageApi,ImagePresetApi,DerivationLifecycle,
│   MediaTransferPreset,CropLatency}Tests.cs, UpgradeFrom021Tests.cs                          # NEW
├── e2e/specs/image-crop.spec.ts                     # NEW
src/admin/tests/media/{cropGeometry,CropFrame,CropDialog,ImagePresetsView}.spec.ts            # NEW

docs/operators/operations/media.md                   # cropping, presets, who manages them, no-enlarge,
                                                     #   metadata, export (FR-030)
docs/operators/reference/configuration.md            # the two variant keys also govern crops
docs/releases/unreleased/70-media-image-presets.md   # release-note fragment with the upgrade note above
```

**Structure Decision**: the existing modular monolith and admin layout. All server work
is in the Media module, as two new vertical slices (`CropImage`, `ImagePresets`) and the
domain and imaging types they need. The two extractions (`LibraryWriter` from
`UploadFileHandler`, and `ImagingSlots` from `VariantService`) exist so that crops can
reuse upload and variant behaviour exactly, rather than copy it. The admin's crop UI lives
in `features/media/crop/`, because the library, the upload area and the editor's picker
all use it.

## Complexity Tracking

None. Every constitution rule is met without an exception.

## Risks

| Risk | Mitigation |
|---|---|
| Memory on large rotated images (orientations 5–8 load with random access) | The pixel limit is checked before decoding (100 MP by default). Concurrency is bounded by the shared `ImagingSlots` (1 on the 2 vCPU reference). `CropLatencyTests` includes a rotated 24 MP case and records peak working set. |
| The dialog's preview and the server's result disagree (rounding, ratio tolerance) | One algorithm in two languages, tested against the same `crop-vectors.json` (IP-13). The server is authoritative, and the response's `reducedFrom` and `enlarged` are shown after saving. |
| Crops starve variant production, or the reverse | One shared bound, by design (FR-016). `media.busy` keeps the crop and its attempt id, so retrying is one click. If operators report contention, separate keys can follow (IP-08). |
| Extracting `LibraryWriter` and `ImagingSlots` regresses upload or variants | The extractions come first, as separate tasks, with the existing `UploadFileTests`, `UploadConsistencyTests` and `VariantProductionExactlyOnceTests` green before any crop code is added. |
| Concurrent retries store orphan bytes | The insert loser removes its bytes at once (IP-07), and the orphan sweep is the backstop (003 FR-012). Quickstart §5.2 checks it. |
| Colour shifts for wide-gamut photos (Display P3) | Results are converted to sRGB, as variants are. The golden test uses an ICC-tagged fixture. |
| Built-in names translated in the admin but compared in English on the server | The server compares against English names and the admin compares against displayed names. Only English ships today, and a translation clash is caught client-side before saving. |

## Deferred (recorded, not built)

- Batch cropping, smart or face-aware cropping, rotation, flipping and filters (spec Out of
  scope).
- Per-block focal points or art direction (spec Out of scope).
- AVIF as a conversion target (spec Assumptions), and still-GIF cropping.
- Separate `Media:Crops:*` configuration keys (IP-08).
- Editable default formats for built-in presets (FR-021).
