# Quickstart Results: Crop and Resize Images to Preset Sizes

**Feature**: 070 | **Quickstart**: [quickstart.md](./quickstart.md) | **Run**: 2026-11-29

What has been shown to work, and what still needs a person in a browser (tasks T067). Automated
results are from this branch. "By hand" items stay open until someone walks them.

## Automated

| Quickstart | Shown by | Result |
|---|---|---|
| §1 Geometry agreed by both sides | `CropPlanTests` and `cropGeometry.spec.ts` over the same 24 cases in `crop-vectors.json` | Pass |
| §1 Encoder: orientations, sizes, formats, metadata, colour | `CropEncodingGoldenTests` (8 orientations, exact sizes, shrink-on-load, free crop, no EXIF/XMP/ICC, sRGB from Display P3, alpha kept or flattened, cancellation) | Pass |
| §1 Upgrade (FR-027, Principle III) | `UpgradeFrom021Tests`: files unchanged, two empty tables, six default presets | Pass |
| §2 Crop an existing image (US1, FR-001 to FR-013, SC-003, SC-004) | `CropImageApiTests` (size, folder, alternative text, derivation, original byte-identical, variants served), `CropDialog.spec.ts`, `CropFrame.spec.ts`, `MediaDetailsPanel.spec.ts`, e2e `image-crop.spec.ts` | Pass |
| §2 Refusals | `CropImageApiTests` (animated GIF and WebP, PDF, missing bytes, out of bounds, ratio mismatch, other site 404, user without upload) | Pass |
| §3 Crop right after upload (US2, FR-017) | `UploadArea.spec.ts` (only finished images offer it; a crop from a row joins the list; in the picker a document is chosen at once, an image is used or cropped, and a crop is chosen), e2e upload-row step | Pass |
| §4 Custom size, free crop, small areas, formats (US3, FR-006a to FR-008) | `CropImageApiTests` (728 × 90, free 2,000 × 1,500, range, pixel limit, PNG/WebP/JPEG conversion, white flattening, extension from format, Social share JPEG), `CropDialog.spec.ts` (modes, warnings, names) | Pass |
| §5 Retries and races (FR-014, FR-015) | `CropImageApiTests` (same attempt gives 201 then 200; 5 concurrent copies give one file and no leftover bytes; stale version 409; trashed 404; storage full 507; import 423; busy 503 with `Retry-After`; encoding timeout `crop_failed`; folder deleted mid-save gives top level) | Pass |
| §6 Crop again (FR-013a) | `DerivationLifecycleTests` (kept on move, alt text, trash and restore; removed when the crop itself is replaced; source gone when the original is trashed or purged), `CropDialog.spec.ts` (same settings, rescaled frame, preset gone becomes a custom size) | Pass |
| §7 Manage presets (US4, FR-018 to FR-025) | `ImagePresetApiTests` (defaults, roles, save, conflict with `current`, first-save race, built-ins, name clashes, ranges, limit of 50, hiding and deleting, import lock), `ImagePresetsView.spec.ts`, e2e presets step | Pass |
| §8 Export and import (US5, FR-026, SC-007) | `MediaTransferPresetTests` (round trip, crop without its original, no presets written when never saved), `ArchiveFromPreviousReleaseTests` (0.2 archive gets the defaults), `MediaPartGoldenTests` (row fields) | Pass |
| §9 Load (SC-002, SC-005) | `CropLatencyTests` on the development machine: banner from 24 MP 134 ms, rotated 24 MP square 239 ms, 1,920 px dialog image 504 ms, 10 concurrent crops with library listing p95 97 ms; e2e dialog usable within 2 s | Pass (reference compose: CI Performance run) |
| SC-006 Accessibility | axe in `CropFrame.spec.ts`, `CropDialog.spec.ts`, `ImagePresetsView.spec.ts`, and the e2e scans of `media`, `crop` and `media-presets` | Pass, after fixing the Built-in badge's contrast, which the e2e scan found |

## By hand (open)

- [ ] §2.5 SC-001 timing: crop an existing image to a banner in under 30 seconds.
- [ ] §2.5 `exiftool` on a downloaded crop of a phone photo shows no GPS or EXIF data.
- [ ] §2 Dragging the frame and its corner handles with a mouse, and with touch on a tablet.
- [ ] §7.3 As a real Editor account, the presets screen is read-only. Tested by API and Vitest,
  not in a browser, because the e2e harness has no Editor sign-in.
- [ ] A screen reader (NVDA or VoiceOver) announces the frame's position as it settles, and
  every dialog control's label.

## Found along the way

- The picker used to choose every upload at once. With cropping, an image that can be cropped
  now waits for **Use** or **Crop and resize** (tasks.md, Implementation notes).
