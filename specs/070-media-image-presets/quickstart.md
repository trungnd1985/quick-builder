# Quickstart: Crop and Resize Images to Preset Sizes

**Feature**: 070 | **Spec**: [spec.md](./spec.md) | **Contracts**: [media-api.yaml](./contracts/media-api.yaml), [site-archive-media.md](./contracts/site-archive-media.md)

How to show the feature works, story by story. The automated suites are named in
[research.md IP-13](./research.md). Steps marked **by hand** need a person in a browser.

## Prerequisites

- `./qb.ps1 start` with a fresh database, one site, and one account each for Administrator,
  Designer and Editor on that site.
- In the site's library, a folder "Shoot" holding:
  - `team.jpg`: a 4,000 × 3,000 JPEG with GPS EXIF and orientation 6 (taken sideways). It
    is `ImageFixtures.RotatedPhoto` scaled up, or any phone photo;
  - `logo.png`: a 600 × 600 PNG with transparency;
  - `anim.gif`: an animated GIF;
  - `brochure.pdf`.
- A page with an Image block, not yet published.

## 1. Automated checks

```powershell
./qb.ps1 test                                   # .NET unit, architecture, integration; admin lint, types, Vitest
cd tests/e2e; npm test -- image-crop.spec.ts
```

Expect:
- `CropPlanTests` and `cropGeometry.spec.ts` to pass over the same `crop-vectors.json`
  (IP-13);
- the crop golden tests to pass for all eight orientations;
- `CropImageApiTests`, `ImagePresetApiTests`, `DerivationLifecycleTests`,
  `MediaTransferPresetTests` and `UpgradeFrom021Tests` to pass;
- the architecture tests to pass unchanged, because every change is inside Media;
- the e2e spec to pass, with no axe violations on the dialog or the presets screen
  (SC-006).

## 2. Crop an existing image (US1: FR-001 to FR-013, SC-001, SC-003, SC-004)

**By hand**, as the Editor:
1. Note `team.jpg`'s public address, size and alternative text ("Our team").
2. Open its details and choose **Crop and resize**.
   - Expect the photo **upright**.
   - Expect the presets in the §1 order of data-model.md, then Custom size and Free crop.
3. Pick **Banner / hero**.
   - Expect a centred frame with 16:5 proportions, as wide as the photo, and the text
     "Result 1,920 × 600".
4. Drag the frame down, then use the Zoom control.
   - Expect the frame to keep its shape and stay inside the photo.
   - Expect the preview to follow.
5. Save. Time steps 2 to 5: under 30 seconds (SC-001).
   - Expect a new `team-banner-hero-1920x600.jpg` in "Shoot" with alternative text "Our
     team", and "Made from team.jpg" in its details.
   - Download it. Expect exactly 1,920 × 600, upright, and no GPS or EXIF
     (`exiftool` shows none) (FR-006, SC-003).
6. Open `team.jpg` again.
   - Expect the same address, size and alternative text as in step 1 (SC-004).
7. Place the new file in the Image block and publish.
   - Expect the published page to offer variants of it in `srcset` (FR-010).

**Refusals** (API, with the Editor's cookie and `X-QuickBuilder-Request: 1`):
- `POST …/files/{anim.gif}/crops` → 400 `media.crop_unsupported`. Same for `brochure.pdf`.
- Send an area that reaches past the right edge → 400 `media.invalid_crop`, `field: area`.
- Sign in as a member with view only, then crop → 403.
- Use another site's id with this file → 404.

## 3. Crop right after upload (US2)

**By hand**, as the Designer, in "Shoot":
1. Upload two photos and a PDF.
   - Expect **Crop and resize** on each finished photo row, and none on the PDF row.
2. While the second photo is still uploading, crop the first with **Social share**.
   - Expect the format to show **JPEG** pre-selected (IP-06).
   - Expect the upload to carry on.
   - Expect the new file to appear in the list without reloading.
3. In the page editor, open the Image block's picker, upload a photo there, and crop it.
   - Expect the picker to select the **cropped** file (FR-017).

## 4. Custom size, free crop, small areas, formats (US3, FR-006a, FR-007, FR-008)

1. On `team.jpg`, choose Custom size 728 × 90 and save.
   - Expect a 728 × 90 file named `…-crop-728x90.jpg`.
2. Choose Custom size and type 9000.
   - Expect the field to explain the 16–8,000 range, and Save to be disabled.
3. Choose Free crop, set the fields to X 100, Y 100, Width 2000, Height 1500, and save.
   - Expect a file of exactly 2,000 × 1,500.
4. On `logo.png` (600 × 600), pick **Square** (1,080 × 1,080).
   - Expect the warning "This area is 600 × 600. The result will be 600 × 600, not 1,080
     × 1,080".
   - Save. Expect a 600 × 600 file (IP-03).
   - Repeat with **Enlarge to exact size** ticked. Expect the quality warning, then 1,080
     × 1,080.
5. On `logo.png`, choose format **JPEG**.
   - Expect the transparency warning and the suggested name to end in `.jpg`.
   - Save. Expect a white background where it was transparent.
   - With **Same as original**, expect the transparency kept.

## 5. Retries and races (FR-014, FR-015)

API:
1. Send the same crop body twice with one `attemptId`.
   - Expect 201, then 200 with the **same** file id. Expect one new file in the library.
2. Send it twice **concurrently** with one new `attemptId`.
   - Expect one file. Expect `MediaOrphanSweepTests`'s storage listing to show no
     leftover bytes after the sweep.
3. Open the dialog on `team.jpg`, replace `team.jpg`'s contents from another tab, then
   save the crop.
   - Expect "This image changed while you were cropping it…" (409), and nothing created.
4. Move a photo to the trash while its dialog is open, then save.
   - Expect "not found", and nothing created.

## 6. Crop again (FR-013a)

1. Replace `team.jpg` with a 3,000 × 2,000 photo.
2. Open `team-banner-hero-1920x600.jpg` and choose **Crop again from original**.
   - Expect Banner selected and the frame scaled to the new size, with "The frame was
     adjusted to the new image".
   - Save. Expect a second banner, and the first unchanged.
3. Replace the **banner's** own contents.
   - Expect "Made from" and Crop again to disappear from its details (IP-12).
4. Move `team.jpg` to the trash.
   - Expect the second banner's details to show "Made from" without a link, and no Crop
     again.

## 7. Manage presets (US4, FR-018 to FR-025)

**By hand**, as the Designer, open **Media → Image presets**:
1. Add "Article header", 1,600 × 900, format WebP. Add "Product", 800 × 800. Hide
   **Portrait / story**. Move "Product" to the top. Save.
2. Add a preset called "square " (lower case, trailing space).
   - Expect "This name is already used by Square".
3. As the Editor, open the screen.
   - Expect the list read-only, with no Save button.
   - Sending `PUT …/image-presets` → 403.
   - Open the crop dialog. Expect Product first, then the rest, and no Portrait / story.
4. Two tabs as the Designer: rename in both, then save both.
   - Expect the second save to be refused with the current list shown (409).
5. Delete "Article header".
   - Expect files previously cropped with it to be unchanged, and their details still to
     show "Article header".
6. On another site, expect the six built-in presets.

## 8. Export and import (US5, FR-026, SC-007)

1. Export the site, then import it as a new site.
   - Expect the presets screen to match step 7, and the cropped files to show "Made from"
     their originals.
2. Import `tests/fixtures/archives/0.2.qbsite`, which is from before 070.
   - Expect success and the six defaults.

## 9. Load (SC-002, SC-005)

```powershell
dotnet test tests/QuickBuilder.IntegrationTests --filter "Category=Performance&FullyQualifiedName~Crop"
```

Expect:
- on the reference compose (2 vCPU, 4 GB), cropping a 24 MP JPEG to Banner completes in
  under 5 seconds;
- with 10 concurrent crops, library listing and published-page p95 stay within the 013
  limits;
- requests over the slot limit answer 503 `media.busy`, and none fail any other way.
