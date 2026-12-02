---
issue: 70
kind: added
breaking: false
config:
  added: []
  changed: ["Media:Variants:MaxConcurrent", "Media:Variants:Timeout"]
  removed: []
background: []
caches: []
manual: []
---
Images can be cropped and resized to an exact size from the media library, in an image's details or straight after upload, using a named preset, a custom width and height, or a free crop. Each crop is saved as a new file beside the original, with the original's alternative text and without camera details or location, and the original never changes. Every site gets six built-in presets (Banner, Social share, Square, Portrait, Card and Thumbnail), and Designers and Administrators can add their own and hide built-ins under Media → Image presets. Presets travel with site exports, and existing files are unchanged. Crops share the `Media:Variants:MaxConcurrent` and `Media:Variants:Timeout` limits with resized copies.
