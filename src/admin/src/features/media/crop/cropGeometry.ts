// The crop geometry of the dialog (070 research IP-02, IP-03, IP-10, IP-11, IP-12). It mirrors the
// server's CropPlan.cs rule for rule; both are tested against tests/fixtures/media/crop-vectors.json,
// so the preview never promises a size the server will not make (IP-13). Every area is in the
// image's upright source pixels; the frame component converts to and from the screen.

import type { CropArea, Size } from '../../../api/media'

export const MIN_SIDE = 16
export const MAX_SIDE = 8000
export const DEFAULT_MAX_PIXELS = 100_000_000

export type Decision =
  | { valid: true; width: number; height: number; enlarged: boolean; reducedFrom: Size | null }
  | { valid: false; field: 'area' | 'target'; reason: 'bounds' | 'small' | 'range' | 'pixels' | 'ratio' }

/** Whether `area` keeps `ratio` to within one source pixel: |w·H − h·W| ≤ max(W, H). */
export function matchesRatio(area: Size, ratio: Size): boolean {
  return Math.abs(area.width * ratio.height - area.height * ratio.width) <= Math.max(ratio.width, ratio.height)
}

/** Why a typed width and height cannot be a target, or null when they can (FR-008). */
export function validateTarget(target: Size): 'whole' | 'range' | null {
  if (!Number.isInteger(target.width) || !Number.isInteger(target.height)) return 'whole'
  if (target.width < MIN_SIDE || target.width > MAX_SIDE || target.height < MIN_SIDE || target.height > MAX_SIDE) return 'range'
  return null
}

/**
 * The size a crop comes out at, or why it cannot be made. `target` null is a free crop. The same
 * rules, in the same order, as CropPlan.Resolve.
 */
export function resolve(image: Size, area: CropArea, target: Size | null, enlarge: boolean, maxPixels = DEFAULT_MAX_PIXELS): Decision {
  if (area.x < 0 || area.y < 0 || area.width < 1 || area.height < 1
    || area.x + area.width > image.width || area.y + area.height > image.height) {
    return { valid: false, field: 'area', reason: 'bounds' }
  }

  if (target === null) {
    return area.width < MIN_SIDE || area.height < MIN_SIDE
      ? { valid: false, field: 'area', reason: 'small' }
      : { valid: true, width: area.width, height: area.height, enlarged: false, reducedFrom: null }
  }

  if (validateTarget(target) !== null) return { valid: false, field: 'target', reason: 'range' }
  if (target.width * target.height > maxPixels) return { valid: false, field: 'target', reason: 'pixels' }
  if (!matchesRatio(area, target)) return { valid: false, field: 'area', reason: 'ratio' }

  if (area.width >= target.width || enlarge) {
    return { valid: true, width: target.width, height: target.height, enlarged: area.width < target.width, reducedFrom: null }
  }

  const reducedHeight = Math.round((area.width * target.height) / target.width)
  return area.width < MIN_SIDE || reducedHeight < MIN_SIDE
    ? { valid: false, field: 'area', reason: 'small' }
    : { valid: true, width: area.width, height: reducedHeight, enlarged: false, reducedFrom: { ...target } }
}

/** The height that goes with `width` at `ratio`. */
const heightFor = (width: number, ratio: Size): number => Math.round((width * ratio.height) / ratio.width)

/** The widest frame of `ratio` that fits in `image`. */
function maxWidthFor(image: Size, ratio: Size): number {
  return Math.min(image.width, Math.floor((image.height * ratio.width) / ratio.height))
}

/** The narrowest frame of `ratio` whose sides are both at least 16 pixels (or the most the image holds). */
function minWidthFor(image: Size, ratio: Size): number {
  let width = Math.max(MIN_SIDE, Math.ceil((MIN_SIDE * ratio.width) / ratio.height))
  while (heightFor(width, ratio) < MIN_SIDE) width++
  return Math.min(width, maxWidthFor(image, ratio))
}

/** Keeps a frame of the given size inside the image, moving it rather than shrinking it. */
function place(image: Size, x: number, y: number, width: number, height: number): CropArea {
  const w = Math.max(1, Math.min(width, image.width))
  const h = Math.max(1, Math.min(height, image.height))
  return {
    x: Math.min(Math.max(0, Math.round(x)), image.width - w),
    y: Math.min(Math.max(0, Math.round(y)), image.height - h),
    width: w,
    height: h,
  }
}

/** The largest frame of `ratio` (or the whole image for a free crop), centred (FR-004). */
export function fitCentred(image: Size, ratio: Size | null): CropArea {
  if (ratio === null) return { x: 0, y: 0, width: image.width, height: image.height }
  const width = Math.max(1, maxWidthFor(image, ratio))
  const height = Math.max(1, heightFor(width, ratio))
  return {
    x: Math.floor((image.width - width) / 2),
    y: Math.floor((image.height - height) / 2),
    width,
    height,
  }
}

/** Moves the frame by whole source pixels, stopping at the image's edges. */
export function clampMove(area: CropArea, image: Size, dx: number, dy: number): CropArea {
  return place(image, area.x + dx, area.y + dy, area.width, area.height)
}

/** Grows (or shrinks) a ratio-locked frame by `delta` pixels of width, about its centre. */
export function resizeLocked(area: CropArea, image: Size, ratio: Size, delta: number): CropArea {
  const width = Math.min(Math.max(area.width + delta, minWidthFor(image, ratio)), maxWidthFor(image, ratio))
  const height = heightFor(width, ratio)
  const cx = area.x + area.width / 2
  const cy = area.y + area.height / 2
  return place(image, cx - width / 2, cy - height / 2, width, height)
}

/** Sets a ratio-locked frame's width exactly (the numeric field), keeping its top left where it can. */
export function setWidthLocked(area: CropArea, image: Size, ratio: Size, width: number): CropArea {
  const w = Math.min(Math.max(Math.round(width), minWidthFor(image, ratio)), maxWidthFor(image, ratio))
  return place(image, area.x, area.y, w, heightFor(w, ratio))
}

export interface EdgeMoves {
  left?: number
  right?: number
  top?: number
  bottom?: number
}

/** Moves a free frame's edges independently; each side stays at least 16 pixels and inside the image. */
export function resizeFree(area: CropArea, image: Size, moves: EdgeMoves): CropArea {
  let left = area.x + (moves.left ?? 0)
  let right = area.x + area.width + (moves.right ?? 0)
  let top = area.y + (moves.top ?? 0)
  let bottom = area.y + area.height + (moves.bottom ?? 0)

  left = Math.max(0, left)
  top = Math.max(0, top)
  right = Math.min(image.width, right)
  bottom = Math.min(image.height, bottom)

  const minW = Math.min(MIN_SIDE, image.width)
  const minH = Math.min(MIN_SIDE, image.height)
  if (right - left < minW) {
    if (moves.left !== undefined) left = right - minW
    else right = left + minW
  }
  if (bottom - top < minH) {
    if (moves.top !== undefined) top = bottom - minH
    else bottom = top + minH
  }

  return place(image, left, top, right - left, bottom - top)
}

/** Fixes a frame to `ratio` from its width, then keeps it inside the image. */
export function lockToRatio(area: CropArea, image: Size, ratio: Size): CropArea {
  return setWidthLocked(area, image, ratio, area.width)
}

/**
 * A recorded area moved onto an image whose size changed (Crop again, FR-013a): scaled on both
 * axes, re-locked to `ratio` when there is one, and kept inside.
 */
export function scaleArea(area: CropArea, from: Size, to: Size, ratio: Size | null): CropArea {
  const sx = to.width / from.width
  const sy = to.height / from.height
  const scaled = place(to, area.x * sx, area.y * sy, Math.max(1, Math.round(area.width * sx)), Math.max(1, Math.round(area.height * sy)))
  return ratio ? lockToRatio(scaled, to, ratio) : scaled
}

/** A distance on the displayed image, in source pixels. */
export function toSource(displayPixels: number, display: Size, image: Size): number {
  return Math.round((displayPixels * image.width) / display.width)
}

/** An area in source pixels, as it sits on the displayed image (fractional, for CSS). */
export function toDisplay(area: CropArea, display: Size, image: Size): CropArea {
  const sx = display.width / image.width
  const sy = display.height / image.height
  return { x: area.x * sx, y: area.y * sy, width: area.width * sx, height: area.height * sy }
}

export type Handle = 'n' | 's' | 'e' | 'w' | 'ne' | 'nw' | 'se' | 'sw'

/**
 * A frame after dragging one of its handles by (dx, dy) source pixels from `start`. With a ratio,
 * only corners resize, the opposite corner stays put and the width decides the height; without
 * one, each edge the handle names moves on its own.
 */
export function resizeFromHandle(start: CropArea, image: Size, ratio: Size | null, handle: Handle, dx: number, dy: number): CropArea {
  if (ratio === null) {
    return resizeFree(start, image, {
      left: handle.includes('w') ? dx : undefined,
      right: handle.includes('e') ? dx : undefined,
      top: handle.includes('n') ? dy : undefined,
      bottom: handle.includes('s') ? dy : undefined,
    })
  }

  const right = start.x + start.width
  const bottom = start.y + start.height
  const grows = handle.includes('e') ? dx : -dx
  // The room on the side the frame grows towards.
  const roomX = handle.includes('w') ? right : image.width - start.x
  const roomY = handle.includes('n') ? bottom : image.height - start.y
  const maxWidth = Math.min(roomX, Math.floor((roomY * ratio.width) / ratio.height))
  const width = Math.min(Math.max(start.width + grows, minWidthFor(image, ratio)), Math.max(1, maxWidth))
  const height = heightFor(width, ratio)
  return place(
    image,
    handle.includes('w') ? right - width : start.x,
    handle.includes('n') ? bottom - height : start.y,
    width,
    height,
  )
}
