# Feature Specification: Crop and Resize Images to Preset Sizes

**Feature Branch**: `070-media-image-presets`

**Created**: 2026-11-29

**Status**: Draft

**Issue**: #70

**Input**: User description: "#70 Crop and resize images to preset sizes. Problem / goal: Editors cannot make an image an exact size. The library stores what was uploaded, and the 013 variants only produce narrower copies at the same aspect ratio for responsive delivery. A banner (for example 1920×600), a social sharing image (1200×630) or a square avatar needs a specific shape. Today the editor has to crop and resize in another tool and upload again. Editors need to crop and resize an image to a named size from the admin, keeping the original. In: a crop-and-resize dialog for images (JPEG, PNG, WebP, AVIF), opened right after upload and from an existing image's details panel; a crop frame locked to the chosen preset's aspect ratio, which the editor can drag and zoom, with a preview of the result at the target size; a free custom width × height option, and a free-ratio crop that keeps the cropped size; the result saved as a new library file in the same folder, the original never changed, the new file with its own alternative text (pre-filled from the original), metadata and 013 variants; server-side processing with the existing image pipeline (orientation, no upscaling past the source without warning, same size, type and permission checks as upload); built-in presets (Banner / hero 1920×600, Social share 1200×630, Square 1080×1080, Portrait / story 1080×1920, Thumbnail 400×400, Card 800×600); site-level presets that can be added, renamed, edited and removed, with built-ins hideable; contract, typed client, i18n, accessible crop controls; export and import of the site's presets (020) with old exports keeping the defaults; unit, integration and end-to-end coverage, and operator documentation. Out: destructive edits or replacing the original; non-destructive crops stored on a block reference (focal point, art direction); rotation, flipping, filters; batch cropping; automatic or smart cropping; documents, GIF animation and other non-image types. Depends on #3 #13 #20."

## Context

Feature 003 (#3) created each site's media library and stores every upload byte for byte as
it arrived. Feature 013 (#13) added folders, alternative text, replacing a file's contents,
and resized variants. Those variants are narrower copies at fixed widths that keep the
original's proportions. Published pages use them to send each visitor a fitting download.
They never change an image's shape, and editors cannot choose them.

Many places on a site need an image of a particular shape and size:

- a wide, short banner or hero at the top of a page (for example 1,920 × 600 pixels);
- the image a social network shows when someone shares a page (1,200 × 630 pixels);
- square avatars and profile pictures, tall story images, and card thumbnails.

Photos rarely come in these shapes. Today an editor has to leave the product, crop and
resize the photo in another tool, and upload the result as a new file. That is slow, it
needs software editors may not have, and it usually loses the original's alternative text
and folder.

This feature adds a **crop and resize** dialog to the media library. The editor picks a
named size (a *preset*) or types a custom one. A crop frame locked to that shape appears
over the image. The editor moves and zooms the frame to choose the part of the photo to
keep, previews the result, and saves it. The result is a **new file** in the library, next
to the original, at exactly the chosen size. The original is never changed, so it can be
cropped again for other sizes.

The product ships with a set of common presets. A site can add its own presets and hide
the built-in ones it does not use, so every editor on the site works from the same list.

## Clarifications

### Session 2026-11-29

- Q: How should an image fit a preset whose shape differs from the photo? → A: The editor
  drags and zooms a crop frame locked to the preset's proportions, and the chosen area is
  scaled to the exact size.
- Q: What should cropping produce? → A: A new library file. The original is kept
  unchanged.
- Q: Where do presets come from? → A: Built-in defaults, plus each site's own presets,
  with built-ins hideable per site.
- Q: Who may change a site's presets: the Administrator-only site-settings permission, or
  Designers too? → A: Designers and Administrators, through a new site-scoped media
  permission, matching who edits the design tokens. Editors use presets but cannot change
  them (FR-020, FR-025).
- Q: When the cropped area has fewer pixels than the target size, what is saved? → A: By
  default, the largest size of the target's shape the area holds, with no enlargement and
  a warning before saving. Per crop, the editor may choose "Enlarge to exact size" after a
  quality warning (FR-007).
- Q: Should cropped files keep the original's embedded camera details and location? → A:
  No. They drop camera details and location, keep the colour profile, and are saved
  upright, as variants are (FR-006).
- Q: Must a cropped file keep the original's format? → A: By default, yes. The editor may
  pick JPEG, PNG or WebP in the dialog instead. A preset can name its own default format,
  and the built-in Social share preset defaults to JPEG so that shared links show a
  preview everywhere (FR-006a, FR-018, FR-021).
- Q: When an original is replaced, what happens to files cropped from it? → A: They stay
  unchanged. Each remembers its crop settings, and its details offer "Crop again from
  original", which reopens the dialog with those settings over the original's current
  contents and saves another new file (FR-013, FR-013a).

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Cropping an existing image to a preset size (Priority: P1)

An Editor is building a landing page and needs a hero banner. In the media library they
open a landscape photo they uploaded last week, choose **Crop and resize**, and pick
**Banner / hero (1,920 × 600)**. A frame with that shape appears over the photo, already
centred and as large as fits. They drag it down so the frame takes in the people in the
photo and not the sky, and zoom in a little. A preview shows the banner as it will be
saved. They save it. A new file named after the original and the size appears in the same
folder, with the original's alternative text already filled in. The original photo is
unchanged.

**Why this priority**: This is the core of the feature. Cropping an image that is already
in the library to a named size delivers the whole value on its own: no outside tools, no
second upload, and the original stays reusable.

**Independent Test**: Upload a 4,000 × 3,000 photo, open it in the library, crop it with
the Banner preset at a chosen position, and save. Check that a new 1,920 × 600 file exists
in the same folder and shows the chosen part of the photo, that the original's bytes,
address and dimensions are unchanged, and that the new file can be chosen in an Image
block and is delivered with variants on a published page.

**Acceptance Scenarios**:

1. **Given** an image in the library and a member holding the upload capability, **When**
   they open its details and choose Crop and resize, **Then** a dialog opens showing the
   image upright, the site's presets, a custom-size option and a free-ratio option.
2. **Given** the dialog is open, **When** the member picks a preset, **Then** a crop frame
   locked to the preset's proportions appears centred on the image, as large as fits, and
   the dialog states the preset's size in pixels.
3. **Given** a crop frame, **When** the member drags it or changes its size by pointer,
   touch or keyboard, **Then** the frame keeps the preset's proportions, stays inside the
   image, and a preview of the result updates.
4. **Given** a chosen crop, **When** the member saves, **Then** a new image file is created
   in the original's folder at exactly the preset's width and height, showing the chosen
   area, and the dialog reports the new file and offers to open it.
5. **Given** the new file has been saved, **When** anyone looks at the original, **Then**
   its contents, public address, dimensions, alternative text and usage are exactly as
   before.
6. **Given** the original has alternative text, **When** the new file is created, **Then**
   its alternative text is pre-filled with the original's, and the member can edit it in
   the dialog before saving or later in the details panel.
7. **Given** a member who can view the library but lacks the upload capability, **When**
   they open an image's details, **Then** Crop and resize is not offered, and a crafted
   request to create a cropped file is refused as forbidden.
8. **Given** a banner cropped from a photo whose contents were later replaced, **When** a
   member opens the banner's details and chooses Crop again from original, **Then** the
   dialog opens over the photo's current contents with the same size, format and frame
   (scaled if the photo's dimensions changed), and saving creates another new file while
   the first banner stays as it was.

---

### User Story 2 - Cropping right after upload (Priority: P1)

A Designer uploads three photos from a shoot to use as social sharing images. As each
upload finishes, its row in the upload results offers **Crop and resize**. They open the
first, pick **Social share (1,200 × 630)**, adjust the frame and save, then do the same for
the others. Each photo now exists twice in the folder: the original and its social-share
version.

**Why this priority**: Most cropping happens at upload time, when the editor knows what the
photo is for. Offering it there saves going back to find each file.

**Independent Test**: Upload two images and one PDF. Check that each image's finished row
offers Crop and resize and the PDF's does not. Crop one image from its row and check that
the new file appears in the current folder and in the list without reloading.

**Acceptance Scenarios**:

1. **Given** an image upload has finished, **When** the member looks at its result row,
   **Then** it offers Crop and resize. Failed uploads, documents and animated images do
   not.
2. **Given** the member opens the dialog from an upload row, **When** they save, **Then**
   the new file lands in the same folder as the uploaded file and appears in the library
   list.
3. **Given** several uploads are still in progress, **When** the member crops a finished
   one, **Then** the other uploads continue unaffected.
4. **Given** the member is choosing an image for an Image block in the editor's media
   picker and uploads one there, **When** they crop it and save, **Then** the picker
   selects the new file, not the original, so it goes into the block in one step.

---

### User Story 3 - Custom sizes and free cropping (Priority: P2)

An Editor needs a 728 × 90 image for a partner's ad slot, which no preset covers. In the
dialog they choose **Custom size**, type 728 and 90, and crop as with a preset. Another
time they only want to cut a distracting edge off a photo without making it any particular
size, so they choose **Free crop**, drag the frame's edges to any shape, and save the area
at its full resolution.

**Why this priority**: Presets cover common cases, but sites always have one-off needs.
Without a custom size the editor is back to an outside tool. It builds on the same frame as
Story 1, so it is a small step after it.

**Independent Test**: Crop an image with a custom size of 728 × 90 and check the result is
exactly that size. Free-crop a 3,000 × 2,000 image to a region of 2,000 × 1,500 source
pixels and check the result is 2,000 × 1,500 and shows that region.

**Acceptance Scenarios**:

1. **Given** the dialog, **When** the member chooses Custom size and enters a width and a
   height, **Then** the frame locks to those proportions and the result is that exact size.
2. **Given** a custom width or height outside the allowed range, or not a whole number,
   **When** the member enters it, **Then** the field explains the allowed range and saving
   is not possible until it is corrected.
3. **Given** the dialog, **When** the member chooses Free crop, **Then** the frame can take
   any proportions, and the result keeps the selected area's size in source pixels without
   any resizing.
4. **Given** a custom size the member uses often, **When** they hold the preset-management
   capability, **Then** the dialog offers to save it as a site preset (Story 4).

---

### User Story 4 - Managing the site's presets (Priority: P2)

A Designer sets up a new site. The company's blog uses 1,600 × 900 article headers and its
shop uses 800 × 800 product shots, and nobody uses tall story images. In the site's media
settings they add **Article header (1,600 × 900)** and **Product (800 × 800)** and hide
**Portrait / story**. From then on every member's Crop and resize dialog on that site lists
exactly the presets the Designer set up.

**Why this priority**: A shared, named list keeps a site consistent: every article header
is the same size, whoever made it. The built-in presets already make the feature usable
without this, so it comes after the core stories.

**Independent Test**: As a Designer, add a preset, rename it, change its size, hide a
built-in preset and delete a custom one. Then sign in as an Editor and check that the
dialog lists exactly the resulting presets in order. Check that another site still shows
the built-in defaults.

**Acceptance Scenarios**:

1. **Given** a new site, **When** anyone opens the dialog, **Then** it lists the built-in
   presets: Banner / hero 1,920 × 600, Social share 1,200 × 630, Square 1,080 × 1,080,
   Portrait / story 1,080 × 1,920, Card 800 × 600 and Thumbnail 400 × 400.
2. **Given** a member holding the preset-management capability, **When** they open the
   site's image presets screen, **Then** they can add a preset (name, width, height and
   default output format),
   rename or resize a custom preset, delete a custom preset, change the order, and hide or
   show each built-in preset.
3. **Given** a preset name already used on the site, compared ignoring case and accents,
   **When** the member saves another preset with it, **Then** the save is refused with a
   message naming the clash.
4. **Given** a custom preset is changed or deleted, **When** anyone looks at files
   previously cropped with it, **Then** those files are unchanged. Presets only describe
   new crops.
5. **Given** an Editor (without the preset-management capability), **When** they open the
   presets screen or send a crafted request to change presets, **Then** they can see the
   list but cannot change it, and the request is refused as forbidden.
6. **Given** two members edit the site's presets at the same time, **When** the second one
   saves, **Then** the save is refused as a conflict and the screen shows the current list
   instead of silently overwriting the first member's change.
7. **Given** every preset is hidden or deleted, **When** anyone opens the dialog, **Then**
   it still offers Custom size and Free crop.

---

### User Story 5 - Presets travel with the site (Priority: P3)

An operator exports a site and imports it into a staging installation. The site's custom
presets and hidden built-ins come with it, so editors on staging see the same dialog. An
export made before this feature imports as a site with the built-in defaults.

**Why this priority**: Feature 020 promises that an export carries the whole site. Presets
are small, but losing them would quietly change what editors see after a move.

**Independent Test**: Export a site with two custom presets and one hidden built-in, import
it into another installation, and check that the presets screen shows the same list.
Import an export made before this feature and check that the site shows the built-in
defaults.

**Acceptance Scenarios**:

1. **Given** a site with custom presets and hidden built-ins, **When** it is exported and
   imported, **Then** the imported site has the same presets, order and hidden built-ins.
2. **Given** an export made before this feature, **When** it is imported, **Then** the site
   has the built-in presets and no custom ones, and the import succeeds without warnings
   about presets.
3. **Given** an export that contains a cropped file, **When** it is imported, **Then** the
   file is an ordinary library file. If its original is also in the export, the details
   still name the original it was made from.

---

### Edge Cases

- **The crop area is smaller than the target size.** For example, the frame covers 900 ×
  280 source pixels but the preset is 1,920 × 600. By default the result is not enlarged:
  it is saved at the largest size of that shape the area holds (900 × 281 here), and the
  dialog says so before saving, with both sizes. The member may instead choose **Enlarge to
  exact size**, and the dialog warns that the result may look soft. This choice is made per
  crop.
- **The whole image is smaller than the preset.** The dialog says so when the preset is
  chosen and applies the rule above.
- **A sideways phone photo.** The image is shown and cropped upright, according to its
  embedded orientation, and the result is upright. The crop is the area the member saw.
- **Transparent PNG, WebP or AVIF.** The result keeps transparency, unless the member
  chooses JPEG. The dialog then warns that transparent areas become white.
- **Animated GIF or animated WebP.** Crop and resize is not offered, because cropping would
  lose the animation. A crafted request is refused with the reason "not supported for this
  file".
- **A still GIF.** Crop and resize is not offered. GIF is left out of this feature, like
  variants, and a still GIF can be converted before upload.
- **Images above the pixel limit, or whose bytes are missing.** These are refused as for
  upload (013 FR-027) and as for unavailable files (003). The dialog is not offered for an
  unavailable file.
- **An image whose dimensions are not yet known** (uploaded before feature 013 and not yet
  reached by the background job, or with a header that could not be read). Crop and resize
  is not offered until its dimensions are recorded. A header that cannot be read never
  offers it.
- **The original is replaced, moved, deleted or put in the trash while the dialog is
  open.** If its contents changed, saving is refused with "This image changed while you
  were cropping it. Reopen it to crop the current version", and nothing is created. If the
  file was moved, the new file lands in the folder the original is in at save time. If it
  was deleted or is in the trash, saving is refused as not found.
- **The original's folder is deleted while the dialog is open.** The new file lands at the
  top level, and the result message says where it went.
- **The same crop is saved twice** (double-click, retry after a dropped connection). At
  most one file is created per save attempt. A retry of the same attempt returns the file
  already created.
- **Name clashes.** The new file is named `<original name>-<preset>-<width>x<height>`
  with the output format's extension, for example `team-photo-banner-hero-1920x600.jpg`. File
  names need not be unique (feature 003), and the member can change the name in the dialog
  before saving.
- **A preset's name contains characters that are not allowed in a file name.** They are
  cleaned from the suggested file name by the same rules as uploads.
- **Storage full or unavailable during save.** Saving is refused with the same reasons as
  upload, nothing is created, and the dialog keeps the crop so the member can retry.
- **A very large image.** The dialog shows a preview-sized copy so it opens quickly. The
  result is always made from the full-resolution original, never from the preview.
- **Keyboard and screen reader use.** The frame can be moved and resized with the keyboard
  in steps of 1 and 10 pixels. Its position and size are announced in source pixels, and
  every control has a label.
- **The site is mid-import.** Saving a crop or changing presets is refused with the same
  "import in progress" reason other writes give.

## Requirements *(mandatory)*

### Functional Requirements

**Crop and resize**

- **FR-001**: Members holding a site's upload capability MUST be able to create a new image
  file from a rectangular area of an existing JPEG, PNG, WebP or AVIF image in that site's
  library, scaled to a chosen width and height. Animated images, GIFs, documents and files
  whose bytes are unavailable MUST NOT be offered for cropping, and requests for them MUST
  be refused.
- **FR-002**: The crop-and-resize dialog MUST be reachable from an image's details panel in
  the library, and from each finished image upload's result row, including uploads made
  inside the editor's media picker.
- **FR-003**: The dialog MUST offer three ways to set the target: one of the site's presets;
  a custom width and height; or free crop, where the area's own size in source pixels is
  the result size.
- **FR-004**: For a preset or custom size, the crop frame MUST keep the target's
  proportions. In free crop it MUST allow any proportions. In every mode the frame MUST
  stay inside the image, start centred and as large as fits, and be movable and resizable
  by pointer, touch and keyboard.
- **FR-005**: The dialog MUST show the image upright according to its embedded orientation,
  MUST state the crop area and the result size in pixels, and MUST show a preview of the
  result's framing before saving.
- **FR-006**: The result MUST show exactly the area the member chose, upright, at the target
  width and height (subject to FR-007), in the output format (FR-006a), with transparency
  kept where the original has it and the format allows it. It MUST NOT carry the
  original's embedded camera details or location, and MUST keep the original's colour
  profile so colours look the same, as for variants (013 FR-023).
- **FR-006a**: The dialog MUST offer an output format: "Same as original" (the default
  unless the preset names another), JPEG, PNG or WebP. A preset that names a format MUST
  pre-select it, and the member MUST be able to change it for that crop. Choosing JPEG for
  an image with transparency MUST warn before saving that transparent areas become white.
- **FR-007**: When the chosen area has fewer source pixels than the target size, the result
  MUST by default be the largest size of the target's shape the area holds, without
  enlargement, and the dialog MUST say so before saving. The member MUST be able to choose
  to enlarge to the exact target size instead, after a warning about image quality.
- **FR-008**: Custom widths and heights MUST be whole numbers from 16 to 8,000 pixels, and
  a result MUST NOT exceed the configured pixel limit for uploads (013 FR-027).
- **FR-009**: The original MUST remain byte for byte unchanged, with the same public
  address, dimensions, alternative text, folder and usage. Cropping MUST NOT count as using
  or replacing the original.
- **FR-010**: The result MUST be an ordinary library file. It MUST be created in the
  original's folder at save time (top level if that folder no longer exists), recorded as
  uploaded by the member who saved it, and given dimensions and 013 variants like any
  upload. It MUST then be subject to every library rule: usage, replace, delete, trash,
  search, export.
- **FR-011**: The result's suggested name MUST be `<original name without extension>-<preset
  name>-<width>x<height>.<extension of the output format>`, cleaned by the upload naming
  rules. Changing the output format in the dialog MUST change the suggested extension. Free
  crop and custom sizes MUST use `crop` in place of the preset name. The member MUST be
  able to change the name before saving.
- **FR-012**: The result's alternative text MUST be pre-filled from the original's. The
  member MUST be able to edit it in the dialog, under the same rules as alternative text
  elsewhere (013 FR-008).
- **FR-013**: The result MUST record which file it was made from, the preset used (if
  any), the crop area in the original's upright pixels, the target size or free crop,
  whether it was enlarged, and the output format. The details panel MUST show "Made from
  <original name>", linked to the original while it exists. Deleting, replacing or moving
  either file MUST NOT change the other.
- **FR-013a**: While the original exists, is available and is not in the trash, a cropped
  file's details panel MUST offer "Crop again from original" to members holding the upload
  capability. It MUST open the dialog over the original's current contents with the
  recorded settings pre-filled, and saving MUST create another new file (FR-010). It MUST
  NOT change the cropped file. When the original's dimensions have changed since the crop,
  the recorded area MUST be scaled to the new dimensions and kept inside the image, and
  the dialog MUST say that the frame was adjusted. A preset that has since been changed or
  deleted MUST NOT be applied: the recorded size is used as a custom size.
- **FR-014**: A save MUST be refused, creating nothing, when the original's contents
  changed since the dialog opened, when the original was deleted or is in the trash, or
  for any reason an upload of the result would be refused (type, size, storage full or
  unavailable, import in progress). Each refusal MUST give a reason the dialog can show.
- **FR-015**: Retrying the same save attempt MUST NOT create a second file.
- **FR-016**: Making the result MUST count toward the same limits on concurrent image
  processing as uploads and variants, so cropping cannot make the admin or public
  surface unresponsive (013 FR-029). A crop that exceeds the configured processing time
  MUST be abandoned and reported to the member as failed, creating nothing.
- **FR-017**: When opened from the editor's media picker, saving MUST select the new file
  in the picker.

**Presets**

- **FR-018**: The product MUST ship these built-in presets, in this order: Banner / hero
  1,920 × 600; Social share 1,200 × 630; Square 1,080 × 1,080; Portrait / story 1,080 ×
  1,920; Card 800 × 600; Thumbnail 400 × 400. Social share MUST default to JPEG output, and
  the others to the original's format. Built-in names MUST be shown in the admin's
  language.
- **FR-019**: Each site MUST have its own preset list: the built-ins it has not hidden,
  plus its custom presets, in an order the site chooses. A new site, and every existing
  site after upgrade, MUST start with all built-ins shown and no custom presets.
- **FR-020**: Members holding a new site-scoped preset-management capability MUST be able
  to add, rename, resize, reorder and delete custom presets, and hide or show built-in
  presets. Built-in presets MUST NOT be renamed, resized or deleted.
- **FR-021**: A custom preset MUST have a name of 1–60 characters, unique on the site among
  all presets (built-in included) ignoring case and accents, a width and height under
  FR-008's rules, and a default output format: same as original (the default), JPEG, PNG
  or WebP. A site MUST hold at most 50 custom presets. Built-in presets' default formats
  MUST NOT be changed.
- **FR-022**: Changing presets MUST be refused as a conflict when the list changed since the
  member loaded it, and MUST NOT change any existing file.
- **FR-023**: Every member who can view the site's library MUST be able to see the site's
  preset list.
- **FR-024**: Preset names MUST be treated as text wherever shown, never as markup.

**Authorization**

- **FR-025**: Creating a cropped file MUST require the upload capability on the site
  (feature 003 FR-025). Viewing presets MUST require the view capability. Changing presets
  MUST require the new preset-management capability, held by Administrator on every site
  and by Designer on the sites they are granted, and not by Editor. All of these MUST
  follow feature 002's not-found versus forbidden rule.

**Export, import and upgrade**

- **FR-026**: Site export (feature 020) MUST include the site's custom presets, their
  order, and its hidden built-ins. For each cropped file it MUST include the recorded crop
  settings (FR-013), and which original it was made from when both are exported. Import MUST restore them. An export without preset
  data MUST import as a site with the built-in defaults.
- **FR-027**: Upgrading MUST NOT change any existing file, and MUST give every existing site
  the built-in defaults.

**Accessibility and language**

- **FR-028**: Every dialog and settings control MUST be usable with the keyboard alone. The
  crop frame MUST be movable and resizable with arrow keys in steps of 1 source pixel, and
  10 with a modifier key. Its position and size MUST be announced in source pixels. Results
  and refusals MUST be announced to assistive technology. These rules extend the admin's
  accessibility rules.
- **FR-029**: All new text MUST be translatable through the admin's existing language
  resources.

**Documentation**

- **FR-030**: The operator documentation MUST describe cropping and resizing, the built-in
  presets, how a site manages its own presets and who may do so, the no-enlargement rule,
  that results drop embedded camera details and location, and how presets travel in
  export and import.

### Key Entities

- **Image preset**: A named target size for cropping, belonging to a site or built into the
  product. It has a name, width and height in pixels, a default output format (same as
  original, JPEG, PNG or WebP), whether it is built in, its position
  in the site's list, and, for built-ins, whether the site hides it.
- **Site preset list**: The ordered set of presets a site's dialog offers, with a revision
  so that concurrent edits can be detected.
- **Crop request**: One save from the dialog. It has the original file and the contents
  version it was opened on, the crop area in upright source pixels, the target size or
  free crop, whether to enlarge, the output format, the new file's name and alternative text, and an attempt
  identifier so that retries are safe. Only the attempt identifier is kept, with the
  cropped file, so that a retry can be answered.
- **Derived-from record** (stored as a *derivation*): On a cropped file, the file it was made from, the preset name
  used (if any), the crop area in the original's upright pixels, the target size or free
  crop, whether it was enlarged, and the output format. It lets "Crop again from original"
  reopen the same settings. It does not tie the two files' lifetimes together.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: An editor can turn an image already in the library into a correctly sized
  banner or social sharing image, from opening its details to the new file appearing, in
  under 30 seconds and without leaving the admin.
- **SC-002**: For a 24-megapixel photo, the dialog shows the image and a usable crop frame
  within 2 seconds of opening, and the saved file appears within 5 seconds of saving, on
  the reference environment.
- **SC-003**: Every result made with a preset or custom size is exactly that size, unless
  the member chose not to enlarge a too-small area, and shows the area the member chose to
  within 1 source pixel at each edge.
- **SC-004**: In 100% of crops, the original's bytes, address, dimensions, alternative text
  and usage are identical before and after.
- **SC-005**: Ten members cropping large images at the same time on one instance do not
  push the response time of browsing the library, or of serving published pages, beyond
  the limits feature 013 sets.
- **SC-006**: A keyboard-only user can choose a preset, position the frame and save a crop,
  and the automated accessibility checks used for the admin report no new violations on
  the dialog or the presets screen.
- **SC-007**: After export and import, the presets screen of the imported site matches the
  exported site's exactly. Imports of exports made before this feature succeed with the
  built-in defaults.

## Assumptions

- "Editor" means any member holding the upload capability: Administrator, Designer and
  Editor by default (feature 003 FR-025).
- Preset management goes to Designers and Administrators (Clarifications, 2026-11-29),
  through its own site-scoped capability, not the Administrator-only site-settings one.
- AVIF is not offered as a conversion target: it is slow to encode and many places where
  images are shared do not show it. An AVIF original can still be cropped as AVIF with
  "Same as original".
- Encoding quality for lossy formats is the same as for variants. It is not a choice in
  the dialog.
- Results drop embedded camera details and location, like variants, because they are new
  images the product generated. Feature 003's rule that uploads are stored unchanged
  applies to originals, which this feature never changes.
- The dialog works from a preview-sized copy of the image for speed, using 013 variants.
  The server makes the result from the full original.
- Cropping is offered only in the admin. Nothing on published pages changes: a cropped file
  is placed in blocks like any other image.
- This feature covers one image at a time. Batch cropping, smart or face-aware cropping,
  rotation, flipping, filters, and per-block focal points or art direction are out of
  scope and may be follow-ups.
- Dependencies: feature 002 (capabilities and roles), 003 (library, upload rules, storage),
  011 (Image block and media picker), 013 (folders, alternative text, variants, pixel
  limit, processing limits, replace), 020 (export and import) and 021 (trash).
